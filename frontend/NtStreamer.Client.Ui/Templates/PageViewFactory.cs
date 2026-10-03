using System;
using Avalonia.Controls;

namespace NtStreamer.Client.Ui.Templates;

/// <summary>Creates the view of a page view model type. Registered by PageRegistrationBuilder.</summary>
public sealed record PageViewFactory(Type ViewModelType, Func<Control> Create);
