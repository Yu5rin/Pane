using System.Diagnostics;
using System.Linq;
using System.Text;

namespace Pane;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 「プロセス開始→Main到達」の計測用に、Mainに入った時刻を最初に控えておく(準備の並べ替えで
        // 計測の意味が変わらないように)。
        DateTime reachedMain = DateTime.Now;

        // 更新の「適用する役」(展開した新版の exe。仕様書 第4.1a節)。data フォルダの決定・二重起動の
        // 判定より前に分ける(一時フォルダに data を作らない・本体として振る舞わない)。
        // 引数の形は配った版との約束(Update/UpdateApplierArgs)。
        if (args.Length > 0 && args[0] == Pane.Update.UpdateApplierArgs.ApplyArg)
        {
            var applyArgs = Pane.Update.UpdateApplierArgs.Parse(args);
            Environment.ExitCode = applyArgs is null ? 2 : WindowsApplierHost.Run(applyArgs);
            return;
        }

        // 設定・ログなどの置き場所を最初に決める(exeの隣の data。初回は以前の場所から引き継ぐ)。
        // ログの置き場所もこれで決まるので、ログを書くより前に行う(AppDataPaths参照)。
        AppDataPaths.Initialize();

        // 実機での不具合調査用ログ(exeの隣の data\logs\)。ハンドルされない例外を
        // JITデバッグダイアログだけでなくログにも残し、後から原因を追いやすくする。
        // Logger.Errorは書き込みを後回しにせずその場で出し切るため、直後にプロセスが
        // 落ちても記録が残る(Logger参照)。
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Logger.Error($"未処理例外(AppDomain): {e.ExceptionObject}");
            Logger.Shutdown();
        };
        Application.ThreadException += (_, e) =>
            Logger.WriteException("未処理例外(UIスレッド)", e.Exception);
        // 2つ目以降のプロセス(既に動いているPaneへファイルを渡すだけのもの)には、ログの読み返し・
        // 設定の読み込み・カスタムCSSの確認は要らない。以前はこれらをMutexの確認より前に行っていたので、
        // エクスプローラーでファイルを開くたびに、渡すだけのプロセスが設定を3回読み(最初の1回は
        // JSONの初回コストで50〜80ms)、ログの末尾を読み返していた(2026-12 の速度の点検)。
        // 引数を読んで、更新直後の旧プロセスを待ち、Mutexを見る、までを先に行い、
        // 1つ目のプロセスになると決まってから、下の「1つ目のプロセスだけの準備」へ進む。

        // コマンドライン引数でのファイル・フォルダ指定(仕様書 N-25 / F-14):
        // Pane.exe <file> / Pane.exe <folder> 。フォルダかどうかの判定は実際に開く段階
        // (PaneApplicationContext.OpenWindow)でDirectory.Existsにより行うため、ここでは
        // ファイルパスかフォルダパスかを区別せずそのまま渡す。
        // "--preload"(B-1: スタートアップ登録から起動されるプリロード常駐フラグ)は
        // ファイルパスではなくフラグとして別扱いにし、それ以外の最初の引数をファイル/フォルダの
        // パスとして扱う。
        bool preload = false;
        // "--stay-resident"(更新で入れ替わった常駐プロセスの後継。UpdateRestartLogic.StayResidentArg)は、
        // 常駐は続けるが、起動時のウィンドウ(開き直す資料)は普通に開く。
        bool stayResident = false;
        string? initialPath = null;
        int? afterUpdatePid = null;
        // 更新のあとの起動(適用する役が付ける)。値は更新前の版。
        string? updatedFrom = null;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--preload", StringComparison.OrdinalIgnoreCase))
            {
                preload = true;
            }
            else if (string.Equals(arg, UpdateRestartLogic.StayResidentArg, StringComparison.OrdinalIgnoreCase))
            {
                stayResident = true;
            }
            else if (string.Equals(arg, "--after-update", StringComparison.OrdinalIgnoreCase))
            {
                // 更新で入れ替わった新しい側として起動された。次の引数が古い側のPID
                // (UpdateService.StartNewVersion)。値が読めなければ待たずに進む。
                if (i + 1 < args.Length && int.TryParse(args[i + 1], out int pid))
                {
                    afterUpdatePid = pid;
                    i++;
                }
            }
            else if (arg == Pane.Update.UpdateApplierArgs.UpdatedFromArg)
            {
                if (i + 1 < args.Length) updatedFrom = args[++i];
            }
            else if (initialPath is null)
            {
                initialPath = arg;
            }
        }

        // 相対パスのまま保持すると、多重起動時(このあとのMutexチェックで既存プロセスが
        // 見つかった場合)に名前付きパイプへ文字列としてそのまま渡り、既存プロセス側の
        // カレントディレクトリを基準に解決されてしまう(docs/調査記録/点検-機能と動作.md「起動済みの
        // ときに相対パスを渡すと、既存プロセスのCWDで解決される」)。今まさに起動した
        // このプロセスのカレントディレクトリを基準に、ここで一度だけ絶対パス化しておく
        // (StartupPathResolver参照)。単独起動(1プロセス目)ではこの処理が無くても
        // 自分自身のカレントディレクトリのままなので偶然正しく動いており、気づかれにくかった。
        initialPath = StartupPathResolver.ResolveToFullPath(initialPath);

        // 入れ替えの最中に起動されたら、開かずに知らせて終わる(exe と dist を読み込むと入れ替えが失敗する)。
        if (SingleInstance.IsUpdateRunning(UpdateService.InstallDirectory))
        {
            Logger.Write("更新の入れ替え中に起動されたため、開かずに終わる");
            if (!preload)
            {
                string file = initialPath is null ? "" : $"\n\n開こうとしたもの: {Path.GetFileName(initialPath)}";
                // このプロセスは導入先の Pane.exe なので、残り続けると入れ替えが「まだ動いている」で
                // 止まる。知らせは数秒で自分から閉じる
                ShowBriefNotice($"Pane は更新中のため、開きませんでした。終わると自動で起動します。{file}");
            }
            Logger.Shutdown();
            return;
        }

        // 古い側が完全に終わるのを待つ。Mutexを取るより前・WebView2に触れるより前に
        // 行う必要がある(理由はLegacyUpdateCleanup.WaitForPreviousProcessExitの説明を参照)。
        //
        // PIDが渡ってくるのは、更新を実行した側にその仕組みが入っている場合だけ。
        // 入っていない版(v1.0.5以前)から更新されたときは引数が空で届くため、
        // 退避ファイルの有無から自分で気づいて待つ経路も併せて用意してある。
        if (afterUpdatePid is int previousPid)
        {
            LegacyUpdateCleanup.WaitForPreviousProcessExit(previousPid);
        }
        else
        {
            LegacyUpdateCleanup.WaitForPreviousProcessExitAfterUpdate();
        }

        // 多重起動制御(仕様書 第8.1節): 名前付きMutexで既存プロセスの有無を判定する。
        // 既に起動中なら、名前付きパイプでファイルパスを渡して新規ウィンドウを頼み、
        // 自分自身はWebView2を含むUIを一切起動せずに即終了する
        // (第8.4節「既存プロセスへのファイルオープン: 300ms以内」・「WebView2プロセスを増やさない」)。
        using var mutex = new Mutex(initiallyOwned: true, SingleInstance.MutexName, out bool createdNew);
        if (!createdNew)
        {
            // 2つ目のプロセスの記録。1つ目と同じ「=== Pane起動」の行にしておく(ログの調べ方を変えないため)。
            AppDataPaths.FlushStartupNotes();
            Logger.Write($"=== Pane起動 args=[{string.Join(",", args.Select(PrivacyLogFormatter.ShortenPath))}] ===(既に動いているPaneがある)");
            Logger.Debug($"=== Pane起動(フルパス) args=[{string.Join(",", args)}] ===");
            if (preload)
            {
                // 既に他プロセスが起動済み(ユーザーが手動で起動済み、または既にpreload常駐中)
                // なら、ログオン時のスタートアップ起動としてこれ以上何もする必要は無い。
                // パイプ経由で新規ウィンドウを頼んでしまうと、ユーザーが見ていないログオン
                // 直後に空のウィンドウが出てしまうため、何も送らずに終了する。
                // 先にいるPaneが手動の起動だと、常駐しないので、最後のウィンドウを閉じるとアイコンごと
                // 終わってしまう。常駐にしてほしいと頼んでから終わる(2026-12 の点検。SingleInstanceProtocol参照)。
                // ウィンドウは開かせない(ログオン直後に空のウィンドウが出てしまうため)。
                bool asked = SingleInstance.TryRequestResident();
                Logger.Write($"--preload起動だが既存プロセスが起動済みのため、ウィンドウは開かずに終了する(常駐の依頼: {(asked ? "受け付けられた" : "応答が無かった")})");
                return;
            }
            if (SingleInstance.TrySendToExistingInstance(initialPath))
            {
                return;
            }
            // 既存プロセスが応答しなかった(クラッシュ後の残留Mutex等)場合は、
            // 自プロセスとして通常どおり起動を続行する。
        }

        // ---- ここから1つ目のプロセスだけの準備 ----
        // 前回の入れ替えが途中で止まっていれば、退避から戻す。戻せなければ直し方を知らせる(退避は残す)。
        if (Pane.Update.FolderReplacer.IsInterrupted(UpdateService.InstallDirectory) && UpdateService.TryRecoverInterrupted())
            Logger.Warn("途中で止まっていた更新の入れ替えを、元に戻した");
        if (!preload && Pane.Update.FolderReplacer.IsInterrupted(UpdateService.InstallDirectory))
        {
            Logger.Warn("更新の入れ替えが途中で止まっている(退避を残している)");
            MessageBox.Show(Pane.Update.FolderReplacer.RecoveryInstructions(UpdateService.InstallDirectory), "Pane の更新",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        // 自分の起動行を書く前に、前回の起動で警告・エラーが出ていなかったかを読み返す
        // (書いた後だと集計範囲が自分自身になってしまう。StartupLogReview参照)。
        StartupLogReview.ReviewPreviousRun();
        // argsには関連付け起動・D&D起動時のファイルの絶対パスがそのまま入る
        // (docs/調査記録/点検-セキュリティ.md B対応。理由はPrivacyLogFormatter参照)。既定ログでは
        // ファイル名だけにし、完全なパスは詳細ログ(Logger.Debug)にのみ残す。
        Logger.Write($"=== Pane起動 args=[{string.Join(",", args.Select(PrivacyLogFormatter.ShortenPath))}] ===");
        Logger.Debug($"=== Pane起動(フルパス) args=[{string.Join(",", args)}] ===");
        LogProcessStartToMainElapsed(reachedMain);
        AppDataPaths.FlushStartupNotes();
        AppDataPaths.RepairCustomCssPath();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        // Shift_JIS(コードページ932)等のANSI系エンコーディングを使えるようにする。
        // .NET (Core以降) は既定でこれらのコードページを同梱していないため必須。
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        ApplyWebView2DefaultBackgroundColorEnvironmentVariable();
        ApplyVerboseLoggingSetting();

        ApplicationConfiguration.Initialize();

        // preload起動時はPaneApplicationContextがウィンドウを1枚も作らないまま待機し続けるため、
        // フォーム生成をトリガーに自動インストールされるWindowsFormsSynchronizationContextが
        // いつまで経ってもインストールされない可能性がある。SingleInstanceServerがUIスレッドへ
        // 安全にPostできるよう、フォームの有無に関わらずここで明示的にインストールしておく
        // (通常起動時に先に済ませておいても副作用は無い)。
        // WindowsFormsSynchronizationContext.InstallIfNeeded()相当はassembly内部限定公開のため
        // 直接呼べず、同じ効果をSetSynchronizationContextで自前実装する。
        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }

        // WebView2環境の生成を、ウィンドウを作るより前から始めておく(2026-12 の速度の点検)。
        // 以前は、ウィンドウの構築・テーマ色の窓の表示が終わったあと(MainForm.OnLoadAsync)で
        // 初めて始まり、その間WebView2の準備が止まっていた。ここで始めれば、下の準備(設定の読み込み・
        // ウィンドウの構築)と並行して進む。常駐(--preload)では既にそうしていた経路を、通常の起動にも
        // 広げたもの。失敗したときは、ウィンドウを開く側(MainForm.OnLoadAsync)が改めて作り直すので、
        // ここでは記録するだけにする。生成は排他制御つきで1回だけ(EnsureEnvironmentAsync)。
        _ = MainForm.EnsureEnvironmentAsync().ContinueWith(
            t => Logger.WriteException("起動直後のWebView2環境の事前生成に失敗(ウィンドウを開くときに改めて試す)", t.Exception!),
            TaskContinuationOptions.OnlyOnFaulted);

        // 前回の更新で退避した古いファイルと作業フォルダを片付ける。
        // 起動時間に影響させないためバックグラウンドで行う(dist.pane-oldの再帰削除は
        // 数十MB分になることがある)。失敗しても次回の起動でまた試す(UpdateService参照)。
        Task.Run(UpdateService.CleanupLeftovers);

        // 古いログファイルも同じくバックグラウンドで片付ける。ログは日付ごとに増え続けるため、
        // 消す仕組みが無いと使った日数ぶん溜まったままになる(StartupLogReview.CleanupOldLogs参照)。
        Task.Run(StartupLogReview.CleanupOldLogs);

        // スタートアップ登録の状態を記録しておく(ログオン時に起動しなかったときの切り分け用)。
        Task.Run(() => StartupService.LogStatus(SettingsService.Load().PreloadOnStartup));

        // 設定ウィンドウが必要とする重い情報を、要求される前に用意しておく。
        Task.Run(WarmUpForSettingsWindow);

        // 2つ目以降の起動からの要求を受ける口は、最初のウィンドウを作るより前に開けておく。
        // 以前は PaneApplicationContext を作り終えてから開けていた。2つ目の起動は、口が開くのを
        // 2秒だけ待ち、開かなければ「先にいるプロセスは応答しない」とみなして自分も本体として
        // 立ち上がる。起動が重いとき(冷えた状態・ウイルス対策の検査中)に、エクスプローラーで
        // 2つのファイルを選んで開くと、この2秒を超えてプロセスが2つになり、プロセスは常に1つ
        // (仕様書 第8.1節)が崩れていた(2026-11 の点検)。
        // 口を先に開けるので、PaneApplicationContext ができる前に要求が届くことがある
        // (作っている途中でダイアログが出て、メッセージが処理される場合)。その間の要求は控えておき、
        // できてから開く。
        PaneApplicationContext? context = null;
        var requestedBeforeReady = new List<string?>();
        var server = new SingleInstanceServer(SynchronizationContext.Current!);
        bool residentRequestedBeforeReady = false;
        server.FileRequested += path =>
        {
            if (context is null) { requestedBeforeReady.Add(path); return; }
            context.OpenWindowFromPipeRequest(path);
        };
        server.ResidentRequested += () =>
        {
            if (context is null) { residentRequestedBeforeReady = true; return; }
            context.RequestStayResident();
        };
        server.Start();

        // Main到達から、PaneApplicationContext を作り始めるまでの時間(ApplicationConfiguration.Initialize、
        // 同期コンテキスト、WebView2環境の事前生成の呼び出し、パイプの受け口など)。2026-12 の速度の点検。
        Logger.Write($"[計測] PaneApplicationContext を作る直前: Main到達から{(int)(DateTime.Now - reachedMain).TotalMilliseconds}ms");
        context = new PaneApplicationContext(initialPath, preload, stayResident, updatedFrom, launchedByUpdate: updatedFrom is not null || afterUpdatePid is not null);
        if (residentRequestedBeforeReady) context.RequestStayResident();
        foreach (string? path in requestedBeforeReady) context.OpenWindowFromPipeRequest(path);
        requestedBeforeReady.Clear();

        Application.Run(context);

        server.Stop();

        // 書き残しを出し切ってから終わる(Loggerのワーカーはバックグラウンドスレッドのため、
        // これが無いと終了直前の数百ms分のログが失われる)。
        Logger.Shutdown();
    }

    /// <summary>
    /// 設定ウィンドウの応答(get-settings)に必要な、時間のかかる情報を先に用意しておく。
    ///
    /// 【実機で起きたこと】
    /// 実機ログ(2026-09-05)で、設定ウィンドウの初回表示に8.5秒かかっていた。
    /// <see cref="SettingsBridge.PostSettingsSnapshot"/>はUIスレッド上で応答を同期的に
    /// 組み立てるが、その中に重いものが2つ含まれている。
    ///   ・<see cref="FontService"/>: 全フォントの列挙と、ファミリごとの等幅判定
    ///     (1つずつテキスト幅を実測する)
    ///   ・<see cref="SettingsBridge.DetectPandocAvailable"/>: 外部プロセスの起動(最大3秒待ち)
    /// どちらもプロセス内で一度計算すれば以後は使い回されるため、「初回だけ」遅い。
    ///
    /// この見立ての裏付けとして、同じログではHelpWindowの事前生成タイマー(本来22.6秒発火)と
    /// 起動時の更新確認タイマー(本来25.1秒)が揃って30.0秒台までずれ込み、設定画面の描画完了
    /// 直後に一斉に発火していた。UIスレッドがその間ふさがっていたことを示している。
    ///
    /// そこで、まだ誰も待っていない起動直後のうちにバックグラウンドで済ませておく。
    /// 失敗しても、必要になった時点で改めて計算されるだけで実害は無い。
    /// </summary>
    /// <summary>数秒で自分から閉じる知らせ。</summary>
    private static void ShowBriefNotice(string text)
    {
        using var form = new Form
        {
            Text = "Pane", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            StartPosition = FormStartPosition.CenterScreen, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            TopMost = true,
        };
        form.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(420, 0), Padding = new Padding(20) });
        using var timer = new System.Windows.Forms.Timer { Interval = 5000 };
        timer.Tick += (_, _) => form.Close();
        form.Shown += (_, _) => timer.Start();
        form.ShowDialog();
    }

    private static void WarmUpForSettingsWindow()
    {
        try
        {
            long startTimestamp = Stopwatch.GetTimestamp();
            int fontCount = FontService.AllFamilies.Count;
            bool pandoc = SettingsBridge.DetectPandocAvailable();
            long elapsedMs = (long)Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            Logger.Write($"[計測] 設定画面の事前準備: {elapsedMs}ms (フォント{fontCount}件, pandoc={pandoc})");
        }
        catch (Exception ex)
        {
            Logger.WriteException("設定画面の事前準備に失敗(必要になった時点で改めて用意する)", ex);
        }
    }

    /// <summary>
    /// 設定「詳細ログを記録する」をLoggerへ反映する。
    ///
    /// 設定ファイルの読み込みより前に出るログ(=このメソッドより上の行)は必ずInfo以上のため、
    /// ここより前の記録が詳細ログ設定によって欠けることはない。
    /// </summary>
    private static void ApplyVerboseLoggingSetting()
    {
        try
        {
            Logger.SetVerbose(SettingsService.Load().VerboseLogging);
        }
        catch (Exception ex)
        {
            // 設定が読めなくても既定(Info以上)のまま起動を続ける。
            Logger.WriteException("詳細ログ設定の読み込みに失敗", ex);
        }
    }

    /// <summary>
    /// [計測] OSがこのプロセスを起こした時刻(<see cref="Process.StartTime"/>)から
    /// <see cref="Main"/>の先頭に到達するまでの経過時間をログへ残す。
    ///
    /// 実機で「初回起動だけ、MainForm生成からWebView2生成までの間に約8.7秒かかる」現象を
    /// 追うために追加した(同じプロセス内の2枚目のウィンドウでは同区間が0msのため、
    /// コードではなくプロセス初回だけの外的コストと分かっている)。この区間は今まで
    /// まったく計測されておらず、単一ファイル(single-file)の展開・.NETランタイムの起動・
    /// アセンブリの読み込みにどれだけかかっているのかが実機ログから分からなかった。
    ///
    /// ここが大きければ原因は起動時の展開・ランタイム側、小さければ原因はMain到達後
    /// (=MainForm構築中の[計測]行を見る)と切り分けられる。取得に失敗しても起動は続行する。
    /// </summary>
    private static void LogProcessStartToMainElapsed(DateTime reachedMain)
    {
        try
        {
            using Process process = Process.GetCurrentProcess();
            DateTime startTime = process.StartTime;
            double elapsedMs = (reachedMain - startTime).TotalMilliseconds;
            Logger.Write($"[計測] プロセス開始→Main到達: {elapsedMs:F0}ms (プロセス開始={startTime:HH:mm:ss.fff})");
        }
        catch (Exception ex)
        {
            // StartTimeは権限やプロセスの状態によっては取得できないことがある。
            // 計測できないだけで起動には影響しないため、記録して続行する。
            Logger.WriteException("[計測] プロセス開始時刻を取得できなかった", ex);
        }
    }

    /// <summary>
    /// 起動時の白フラッシュ対策(公式ドキュメントが既知不具合として挙げている回避策)。
    ///
    /// CoreWebView2Controller.DefaultBackgroundColorの公式ドキュメントには
    /// 「There is a known issue with background color where just setting the color by property can
    /// still leave the app with a white flicker before the DefaultBackgroundColor property takes
    /// effect. Setting the color via environment variable solves this issue.」と明記されている。
    /// すなわちプロパティ設定(MainForm.ApplyInitialWebViewBackground等)だけでは白のちらつきが
    /// 残りうるため、環境変数WEBVIEW2_DEFAULT_BACKGROUND_COLORでも同じ色を渡す。
    ///
    /// 呼ぶ位置: CoreWebView2Environment.CreateAsync(MainForm.EnsureEnvironmentAsync)より前で
    /// なければ効かないため、Main冒頭のここで設定する。
    ///
    /// 値の形式: 0xAARRGGBB。公式ドキュメントの「The value must be a hex value that can optionally
    /// prepend a 0x. The value must account for the alpha value which is represented by the first
    /// 2 digits.」に従い、先頭2桁のアルファ(不透明=FF)を必ず含める。
    /// 色そのものはMainForm.ResolveInitialThemeBackgroundColor(=ResolveThemeBackgroundColor)から
    /// 取るため、WinForms側のBackColor/DefaultBackgroundColorと必ず同じ色になる(色の値をここに
    /// 書き写さない。二重管理を避けるため)。
    ///
    /// 重要(方針): 既存の「WebView2をVisible=falseで生成し、JSからのinitial-render-ready受信または
    /// フォールバックタイマーで表示する」機構(MainForm/SettingsWindow/HelpWindow)は撤去しない。
    /// あちらは実機で白フラッシュが直らなかった末に採用された機構であり、いま実機で効いている
    /// 可能性がある。環境変数と同時に外すと、白フラッシュが再発したときにどちらが原因か切り分け
    /// できなくなるため、この環境変数は「足すだけ」にとどめる。
    ///
    /// 起動後のテーマ切替については、公式ドキュメントのとおり環境変数は一度設定したら以降は
    /// プロパティ側で変更する必要がある。Paneではテーマ変更時のDefaultBackgroundColor設定が
    /// 既にその役目を担っているため、ここでの追加対応は不要(起動時の1回だけ効けばよい)。
    /// </summary>
    private static void ApplyWebView2DefaultBackgroundColorEnvironmentVariable()
    {
        try
        {
            Color background = MainForm.ResolveInitialThemeBackgroundColor(out bool isDark);
            string value = $"0xFF{background.R:X2}{background.G:X2}{background.B:X2}";
            Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", value);
            Logger.Write($"WEBVIEW2_DEFAULT_BACKGROUND_COLOR={value} (isDark={isDark})");
        }
        catch (Exception ex)
        {
            // 設定ファイルが壊れている等でテーマを解決できなくても、起動自体は続行する
            // (白フラッシュ対策が1層減るだけで、既存の非表示+タイマー機構は効いている)。
            Logger.WriteException("WEBVIEW2_DEFAULT_BACKGROUND_COLORの設定に失敗", ex);
        }
    }
}
