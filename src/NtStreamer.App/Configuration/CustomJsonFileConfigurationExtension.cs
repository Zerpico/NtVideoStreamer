using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NtStreamer.Application.Configuration;
using System.Text.Json;
using System.Text.Json.Serialization;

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
            configFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NtStreamer", "server_config.json");
            isCreateDefault = true;
        }

        var jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
            TypeInfoResolver = SerializationConfigContext.Default
        };

        var customConfigProvider = new AppConfigurationProvider<TConfigModel>(configFilePath, jsonOptions);
        builder.Configuration.AddCustomJsonFile(customConfigProvider, configFilePath, jsonOptions, isCreateDefault);
        builder.Services.AddSingleton<IAppConfigurationProvider<TConfigModel>>(customConfigProvider);

        // вместо builder.Services.Configure<TConfigModel>(builder.Configuration):
        builder.Services.AddSingleton<IOptionsMonitor<TConfigModel>>(sp =>
            new AppOptionsMonitor<TConfigModel>(customConfigProvider));
        builder.Services.AddSingleton<IOptions<TConfigModel>>(sp =>
            Microsoft.Extensions.Options.Options.Create(sp.GetRequiredService<IAppConfigurationProvider<TConfigModel>>().Current));
    }

    public static void AddCustomJsonFile<TConfigModel>(this IConfigurationBuilder builder,
        IAppConfigurationControlProvider<TConfigModel> updaterProvider,
        string path,
        JsonSerializerOptions jsonOptions,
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
            s.JsonOptions = jsonOptions;
            s.IsCreateDefault = isCreateDefault;
        });
    }

    private static IConfigurationBuilder AddCustomJsonFile<TConfigModel>(this IConfigurationBuilder builder,
        Action<CustomJsonConfigurationSource<TConfigModel>>? configureSource) where TConfigModel : class, new()
        => builder.Add(configureSource);
}
