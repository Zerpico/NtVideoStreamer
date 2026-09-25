namespace NtStreamer.Core.Abstractions;

/// <summary>
/// Что нужно знать о подписчике телеметрии: кто он, к какому соединению привязан и сколько
/// пакетов потерял. Отделено от IMediaSubscriber: не всякий "зритель" получает пакеты напрямую
/// </summary>
public interface ISubscriberIdentity
{
    string SubscriberId { get; }
    string ConnectionId { get; }
    long DroppedPackets { get; }
}

/// <summary>
/// Подписчик, который для канала - ОДИН получатель пакетов, но обслуживает N клиентов
/// (общий мьюксер + зрители). В метриках фигурируют участники, не группа
/// </summary>
public interface ISubscriberGroup
{
    IEnumerable<ISubscriberIdentity> GetMembers();
}
