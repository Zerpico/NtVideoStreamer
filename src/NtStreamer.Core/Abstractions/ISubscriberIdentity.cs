namespace NtStreamer.Core.Abstractions;

/// <summary>
/// Всё, что нужно знать о подписчике телеметрии: кто он, какому соединению принадлежит
/// и сколько пакетов потерял. Отделено от <see cref="IMediaSubscriber"/>, потому что
/// не всякий «зритель» получает пакеты канала напрямую — см. <see cref="ISubscriberGroup"/>.
/// </summary>
public interface ISubscriberIdentity
{
    string SubscriberId { get; }
    string ConnectionId { get; }
    long DroppedPackets { get; }
}

/// <summary>
/// Подписчик, который для канала является ОДНИМ получателем пакетов, но обслуживает N
/// конечных клиентов (общий мьюксер + его зрители). В метриках должны фигурировать
/// участники, а не сама группа.
/// </summary>
public interface ISubscriberGroup
{
    IEnumerable<ISubscriberIdentity> GetMembers();
}
