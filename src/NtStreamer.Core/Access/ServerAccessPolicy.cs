namespace NtStreamer.Core.Access;

/// <summary>
/// Режим доступа сервера. В демо-режиме разрешены только чтение, просмотр и подписки;
/// изменяющие операции запрещены независимо от интерфейса и учётных данных.
/// </summary>
public interface IServerAccessPolicy
{
    bool IsDemoMode { get; }
}

/// <summary>
/// Неизменяемый режим доступа, вычисленный один раз при запуске приложения.
/// </summary>
public sealed class ServerAccessPolicy : IServerAccessPolicy
{
    public const string DemoModeEnvironmentVariable = "NTSTREAMER_DEMO_MODE";

    public ServerAccessPolicy(bool isDemoMode)
    {
        IsDemoMode = isDemoMode;
    }

    public bool IsDemoMode { get; }

    public static ServerAccessPolicy FromEnvironment() =>
        new(ParseDemoMode(Environment.GetEnvironmentVariable(DemoModeEnvironmentVariable)));

    /// <summary>
    /// Пустое значение и стандартные false/0 выключают режим. Некорректное значение
    /// останавливает запуск, чтобы опечатка не отключила защиту незаметно.
    /// </summary>
    public static bool ParseDemoMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        string normalized = value.Trim();
        if (normalized.Equals("true", StringComparison.OrdinalIgnoreCase) || normalized == "1")
            return true;
        if (normalized.Equals("false", StringComparison.OrdinalIgnoreCase) || normalized == "0")
            return false;

        throw new InvalidOperationException(
            $"{DemoModeEnvironmentVariable} must be true/false or 1/0; received '{value}'.");
    }
}

/// <summary>Изменяющая операция вызвана в демо-режиме.</summary>
public sealed class DemoModeException : InvalidOperationException
{
    public DemoModeException() : base("Недоступно в демо-режиме.")
    {
    }
}
