namespace NtStreamer.Application.Configuration;

public interface IAppConfigurationProvider<TConfigModel> where TConfigModel : class, new()
{
    TConfigModel Current { get; }
    Task SaveAsync(TConfigModel modifyAction, CancellationToken cancellationToken);
}

public interface IAppConfigurationUpdater<TConfigModel> where TConfigModel : class, new()
{
    event EventHandler<TConfigModel> OnUpdated;
}

public interface IAppConfigurationControlProvider<TConfigModel> : IAppConfigurationProvider<TConfigModel>,
    IAppConfigurationUpdater<TConfigModel>
    where TConfigModel : class, new()
{
    void CreateDefault();
}