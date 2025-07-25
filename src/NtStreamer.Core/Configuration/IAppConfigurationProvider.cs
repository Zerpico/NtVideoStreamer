namespace NtStreamer.Core.Configuration;

public interface IAppConfigurationProvider<TConfigModel> where TConfigModel : class, new()
{
    /// <summary> Сохранение конфигурации </summary>
    Task SaveAsync(TConfigModel modifyAction, CancellationToken cancellationToken);

    /// <summary> Сохранение конфигурации </summary>
    void Save(TConfigModel modifyAction);
}

public interface IAppConfigurationUpdater<TConfigModel> where TConfigModel : class, new()
{
    /// <summary> Событие, вызываемое при обновлении конфигурации. </summary>
    event EventHandler<TConfigModel> OnUpdated;
}

public interface IAppConfigurationControlProvider<TConfigModel> : IAppConfigurationProvider<TConfigModel>,
    IAppConfigurationUpdater<TConfigModel>
    where TConfigModel : class, new()
{
    void CreateDefault();
}