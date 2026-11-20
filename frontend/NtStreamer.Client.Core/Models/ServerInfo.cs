using System;

namespace NtStreamer.Client.Core.Models;

/// <summary>A server the app connects to. <see cref="Id"/> is stable and identifies the server in the saved list.</summary>
public sealed record ServerInfo(string Id, string Name, Uri Address);
