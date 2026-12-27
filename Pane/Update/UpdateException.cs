namespace Pane.Update;

/// <summary>そのまま画面に出せる日本語の理由を持つ失敗。</summary>
internal sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }
    public UpdateException(string message, Exception inner) : base(message, inner) { }
}
