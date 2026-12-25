namespace Fineage.Accounts;

public sealed class LobbyResult<T>
{
    public bool Ok { get; init; }

    public T? Value { get; init; }

    public string Code { get; init; } = "";

    public string Message { get; init; } = "";

    public static LobbyResult<T> Success(T value) => new() { Ok = true, Value = value };

    public static LobbyResult<T> Fail(string code, string message) => new() { Code = code, Message = message };

    public LobbyResult<TOut> Forward<TOut>() => LobbyResult<TOut>.Fail(Code, Message);
}