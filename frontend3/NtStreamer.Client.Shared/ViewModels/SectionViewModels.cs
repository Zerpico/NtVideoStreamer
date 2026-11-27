using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Servers;

namespace NtStreamer.Client.Shared.ViewModels;

// ViewModel разделов, у которых пока нет данных. Когда раздел наполняется, его класс переезжает в свой файл.

public sealed class LibraryViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog);

public sealed class StatisticsViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog);

public sealed class SettingsViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog);
