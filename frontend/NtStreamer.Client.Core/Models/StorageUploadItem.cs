using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;

namespace NtStreamer.Client.Core.Models;

/// <summary>Lifecycle of a queued upload.</summary>
public enum StorageUploadState
{
    Queued,
    Running,
    Completed,
    Failed,
    Canceled,
}

/// <summary>
/// One file in the upload queue. The file itself is not held in memory: <see cref="OpenAsync"/> opens a
/// fresh read stream each time the upload runs, which is what makes retry possible.
/// </summary>
public sealed class StorageUploadItem : ObservableObject
{
    private double _progress;
    private StorageUploadState _state = StorageUploadState.Queued;
    private string? _error;

    public StorageUploadItem(string name, long length, Func<CancellationToken, Task<Stream>> openAsync)
    {
        Name = name;
        Length = length;
        OpenAsync = openAsync;
    }

    public string Name { get; }

    /// <summary>Size in bytes, or -1 when unknown.</summary>
    public long Length { get; set; }

    public string SizeDisplay => Length > 0 ? FormatHelpers.FormatBytes(Length) : "";

    /// <summary>Opens a fresh read stream over the source file.</summary>
    public Func<CancellationToken, Task<Stream>> OpenAsync { get; }

    public CancellationTokenSource Cancellation { get; private set; } = new();

    public double Progress
    {
        get => _progress;
        private set
        {
            if (SetProperty(ref _progress, value))
                OnPropertyChanged(nameof(ProgressText));
        }
    }

    public StorageUploadState State
    {
        get => _state;
        private set
        {
            if (SetProperty(ref _state, value))
                NotifyState();
        }
    }

    public string? Error
    {
        get => _error;
        private set => SetProperty(ref _error, value);
    }

    public string ProgressText => State switch
    {
        StorageUploadState.Completed => "Готово",
        StorageUploadState.Canceled => "Отменено",
        StorageUploadState.Failed => "Ошибка",
        _ => $"{Progress:0}%",
    };

    public bool IsRunning => State == StorageUploadState.Running;

    public bool IsQueued => State == StorageUploadState.Queued;

    public bool IsCompleted => State == StorageUploadState.Completed;

    public bool IsFailed => State == StorageUploadState.Failed;

    public bool IsCanceled => State == StorageUploadState.Canceled;

    public bool IsActive => State is StorageUploadState.Queued or StorageUploadState.Running;

    public bool CanCancel => IsActive;

    public bool CanRetry => State is StorageUploadState.Failed or StorageUploadState.Canceled;

    public bool IsFinished => State is StorageUploadState.Completed or StorageUploadState.Failed or StorageUploadState.Canceled;

    /// <summary>Puts the item back in the queue (fresh cancellation source, cleared error).</summary>
    public void MarkQueued()
    {
        if (Cancellation.IsCancellationRequested)
        {
            Cancellation.Dispose();
            Cancellation = new CancellationTokenSource();
        }

        Progress = 0;
        Error = null;
        State = StorageUploadState.Queued;
    }

    public void MarkRunning() => State = StorageUploadState.Running;

    public void ReportProgress(double fraction) => Progress = Math.Clamp(fraction, 0d, 1d) * 100d;

    public void MarkCompleted()
    {
        Progress = 100;
        State = StorageUploadState.Completed;
    }

    public void MarkFailed(string error)
    {
        Error = error;
        State = StorageUploadState.Failed;
    }

    public void MarkCanceled() => State = StorageUploadState.Canceled;

    public void RequestCancel()
    {
        if (IsActive)
            Cancellation.Cancel();
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsQueued));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(IsCanceled));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(IsFinished));
    }
}
