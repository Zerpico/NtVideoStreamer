using Microsoft.Extensions.Configuration;
using NtStreamer.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NtStreamer.App.Configuration;

internal static class CustomJsonFileConfigurationExtension
{
    public static void AddCustomConfiguration<TConfigModel>(this IHostApplicationBuilder builder)
        where TConfigModel : class, new()
    {
        //получаем переменную конфига, или устаналиваем по умолчанию
        bool isCreateDefault = false;
        var configFilePath = builder.Configuration.GetValue<string>("APP_CONFIG_FILE");
        if (string.IsNullOrEmpty(configFilePath))
        {
            configFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NtStreamer", "server_config.json");
            isCreateDefault = true;
        }

        var customConfigProvider = new AppConfigurationProvider<TConfigModel>(configFilePath);
        builder.Configuration.AddCustomJsonFile(customConfigProvider, configFilePath, isCreateDefault);
        builder.Services.AddSingleton<IAppConfigurationProvider<TConfigModel>>(customConfigProvider);
    }

    public static void AddCustomJsonFile<TConfigModel>(this IConfigurationBuilder builder,
        IAppConfigurationControlProvider<TConfigModel> updaterProvider,
        string path,
        bool isCreateDefault = false)
        where TConfigModel : class, new()
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(path);

        builder.AddCustomJsonFile<TConfigModel>(s =>
        {
            s.Path = path;
            s.ResolveFileProvider();
            s.UpdaterProvider = updaterProvider;
            s.IsCreateDefault = isCreateDefault;
        });
    }

    private static IConfigurationBuilder AddCustomJsonFile<TConfigModel>(this IConfigurationBuilder builder,
        Action<CustomJsonConfigurationSource<TConfigModel>>? configureSource) where TConfigModel : class, new()
        => builder.Add(configureSource);

}