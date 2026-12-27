# Pane のインストールとアンインストール。「インストール.cmd」「アンインストール.cmd」から呼ばれる。
#
#   installer.ps1                        入れる先を尋ねる(空欄ならこのフォルダ)
#   installer.ps1 -Destination D:\Pane   指定した先へ入れる
#   installer.ps1 -Uninstall             このフォルダから取り除く(data フォルダは残す)
#
# やることは、配布物のファイル(package-files.txt)を写し、「入れたファイルの一覧」
# (installed-files.txt)を書くこと。Pane の更新は、この一覧があるフォルダだけを入れ替える。
# 一覧の形式は Pane\Update\PackageFiles.cs と合わせる(UTF-8、1行1ファイル、区切りは "/"、# はコメント)。
[CmdletBinding()]
param(
    [string]$Destination = "",
    [switch]$Uninstall,
    # 確認の問いかけをしない(試験用)
    [switch]$Yes
)

$ErrorActionPreference = "Stop"

$ListName = "installed-files.txt"
$PackageListName = "package-files.txt"
$MarkerName = "update-in-progress.txt"
$BackupName = ".update-backup"
$Utf8 = New-Object System.Text.UTF8Encoding($false)

function Test-SafeName([string]$name) {
    if ([string]::IsNullOrWhiteSpace($name) -or $name.Contains(":") -or $name.StartsWith("/")) { return $false }
    $parts = $name.Split("/")
    foreach ($part in $parts) {
        if ($part.Length -eq 0 -or $part.EndsWith(".") -or $part.EndsWith(" ")) { return $false }
    }
    return ($parts[0] -ne "data" -and $parts[0] -ne $BackupName -and $name -ne $MarkerName)
}

# 一覧を読む。無ければ $null。外を指す名前があれば、何もせずに止める。
function Read-List([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    $names = @()
    foreach ($raw in [System.IO.File]::ReadAllLines($path, $Utf8)) {
        $line = $raw.Trim().Replace("\", "/")
        if ($line.Length -eq 0 -or $line.StartsWith("#")) { continue }
        if (-not (Test-SafeName $line)) { throw "一覧に扱えない名前があります: $line（$path）" }
        $names += $line
    }
    return ,$names
}

# このフォルダの Pane が動いていないことを確かめる。場所を読めないプロセス(管理者として
# 動いている、別の利用者)があっても止めず、実行ファイルを開けるかで見分ける。
function Assert-NotRunning([string]$folder) {
    $exe = Join-Path $folder "Pane.exe"
    foreach ($process in @(Get-Process -Name Pane -ErrorAction SilentlyContinue)) {
        $path = $null
        try { $path = $process.Path } catch { }
        if ($path -and ([string]::Equals($path, $exe, [StringComparison]::OrdinalIgnoreCase))) {
            throw "Pane が動いています。通知領域のアイコンから「Pane を終了」してから、やり直してください。"
        }
    }
    if (Test-Path -LiteralPath $exe) {
        try { [System.IO.File]::Open($exe, "Open", "ReadWrite", "None").Dispose() }
        catch { throw "Pane.exe を使っているものがあります。Pane を終了してから、やり直してください。($($_.Exception.Message))" }
    }
}

function Remove-Listed([string]$folder, [string[]]$names) {
    foreach ($name in $names) {
        $path = Join-Path $folder $name
        if (Test-Path -LiteralPath $path -PathType Leaf) { Remove-Item -LiteralPath $path -Force }
    }
    # 空になったフォルダだけを消す。利用者のファイルがあれば残る。
    $folders = @($names | ForEach-Object { Split-Path $_ -Parent } | Where-Object { $_ } | Sort-Object -Unique | Sort-Object Length -Descending)
    foreach ($relative in $folders) {
        $path = Join-Path $folder $relative
        if ((Test-Path -LiteralPath $path -PathType Container) -and -not (Get-ChildItem -LiteralPath $path -Force | Select-Object -First 1)) {
            Remove-Item -LiteralPath $path -Force
        }
    }
}

function Remove-UpdateLeftovers([string]$folder) {
    $marker = Join-Path $folder $MarkerName
    $backup = Join-Path $folder $BackupName
    if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Recurse -Force }
    if (Test-Path -LiteralPath $marker) { Remove-Item -LiteralPath $marker -Force }
    $staged = Join-Path $folder "Pane.exe.update-new"
    if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged -Force }
}

$Source = [System.IO.Path]::GetFullPath($PSScriptRoot).TrimEnd("\", "/")

if ($Uninstall) {
    $folder = if ($Destination) { [System.IO.Path]::GetFullPath($Destination).TrimEnd("\", "/") } else { $Source }
    $names = Read-List (Join-Path $folder $ListName)
    if ($null -eq $names) { throw "入れたファイルの一覧がありません。フォルダの中身を確かめて、手で削除してください: $folder" }
    Write-Host "次のフォルダから Pane を取り除きます(data フォルダと、自分で足したファイルは残ります)。"
    Write-Host "  $folder"
    Write-Host "ファイルの関連付けや自動起動を使っている場合は、先に Pane の設定で切ってください。"
    if (-not $Yes -and (Read-Host "続けますか? (y/N)") -ne "y") { Write-Host "中止しました。"; exit 1 }
    Assert-NotRunning $folder
    Remove-Listed $folder $names
    Remove-UpdateLeftovers $folder
    Remove-Item -LiteralPath (Join-Path $folder $ListName) -Force
    Write-Host "取り除きました。"
    exit 0
}

$package = Read-List (Join-Path $Source $PackageListName)
if ($null -eq $package) { throw "$PackageListName がありません。配布元の ZIP を展開したフォルダから実行してください。" }
foreach ($name in $package) {
    if (-not (Test-Path -LiteralPath (Join-Path $Source $name) -PathType Leaf)) { throw "配布物が欠けています: $name。ZIP を展開し直してください。" }
}

if (-not $Destination -and -not $Yes) {
    Write-Host "Pane を入れるフォルダを入力してください。いま使っている Pane のフォルダを指定すると、そこへ入れ直します。"
    $Destination = Read-Host "入れる先(空欄ならこのフォルダ)"
}
$Destination = $Destination.Trim().Trim('"')
$target = if ($Destination) { [System.IO.Path]::GetFullPath($Destination).TrimEnd("\", "/") } else { $Source }
$inPlace = [string]::Equals($target, $Source, [StringComparison]::OrdinalIgnoreCase)

# 途中で止まった入れ替えがあるフォルダを、そのまま「入れた」ことにしない。
# ファイルが古い版と混ざっていても見分けられず、退避を消すと戻せなくなる。
if ($inPlace -and (Test-Path -LiteralPath (Join-Path $target $MarkerName))) {
    throw "このフォルダは更新が途中で止まっています。ZIP を別の場所に展開し、そこの「インストール.cmd」でこのフォルダを指定してください: $target"
}

New-Item -ItemType Directory -Force -Path $target | Out-Null
Assert-NotRunning $target
$previous = Read-List (Join-Path $target $ListName)

if (-not $inPlace) {
    [System.IO.File]::WriteAllText((Join-Path $target $MarkerName), "updating`n「インストール.cmd」をもう一度実行してください。`n", $Utf8)
    foreach ($name in $package) {
        $to = Join-Path $target $name
        New-Item -ItemType Directory -Force -Path (Split-Path $to -Parent) | Out-Null
        # 一覧に無いのに同じ名前があれば、利用者が置いたもの。別の名前で残す
        if ($null -ne $previous -and $previous -notcontains $name -and (Test-Path -LiteralPath $to -PathType Leaf)) {
            $keep = "$to.user-backup"
            for ($i = 2; (Test-Path -LiteralPath $keep); $i++) { $keep = "$to.user-backup$i" }
            Move-Item -LiteralPath $to -Destination $keep
        }
        Copy-Item -LiteralPath (Join-Path $Source $name) -Destination $to -Force
    }
}
if ($null -ne $previous) {
    Remove-Listed $target @($previous | Where-Object { $package -notcontains $_ })
}
$lines = @("# Pane が入れたファイルの一覧です。更新はここにあるファイルだけを入れ替えます。") + $package
[System.IO.File]::WriteAllLines((Join-Path $target $ListName), [string[]]$lines, $Utf8)
Remove-UpdateLeftovers $target

Write-Host ""
Write-Host "Pane を入れました: $target"
Write-Host "Pane.exe をダブルクリックして使ってください。"
