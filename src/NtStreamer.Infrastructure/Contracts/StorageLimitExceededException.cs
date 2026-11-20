namespace NtStreamer.Infrastructure.Contracts;

/// <summary>
/// Загрузка отклонена лимитом размера файла или квотой хранилища.
/// HTTP-слой отдаёт на неё 413 Payload Too Large.
/// </summary>
public sealed class StorageLimitExceededException : Exception
{
    public StorageLimitExceededException(string message) : base(message)
    {
    }
}
