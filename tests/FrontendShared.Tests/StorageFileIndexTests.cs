using FluentAssertions;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.Client.Core.Services.Storage;
using NtStreamer.SDK;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Models.Responses;

namespace FrontendShared.Tests;

/// <summary>
/// Постраничный список файлов хранилища: склейка окон, отбрасывание повторов, закрытие окна,
/// откат на v1 у старого сервера и жизнь закреплённых записей через обновление.
/// </summary>
/// <remarks>
/// Диспетчер в этих тестах исполняет всё на месте, поэтому состояние списка видно сразу после
/// <c>await</c> - ровно так, как его видит поток UI.
/// </remarks>
public class StorageFileIndexTests
{
    /// <summary>
    /// Опора порядка: сервер отдаёт новые сверху, поэтому чем больше номер строки, тем файл старше.
    /// </summary>
    private static readonly DateTime Epoch = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task RefreshAsync_TakesFirstWindowAndLeavesRestOnServer()
    {
        StorageClient client = new(Window(7));
        StorageFileIndex index = NewIndex(pageSize: 3);

        await index.RefreshAsync(client, TestContext.Current.CancellationToken);

        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(3).Select(f => f.Id));
        index.LoadedCount.Should().Be(3);
        index.TotalCount.Should().Be(7);
        index.HasMore.Should().BeTrue();
        index.IsEmpty.Should().BeFalse();
        index.IsLoaded.Should().BeTrue();
        index.IsLoading.Should().BeFalse();
        index.IsLoadingMore.Should().BeFalse();
        client.PageRequests.Should().Equal((3, 0));
    }

    [Fact]
    public async Task LoadNextPageAsync_AppendsNextWindowInServerOrder()
    {
        StorageClient client = new(Window(7));
        StorageFileIndex index = NewIndex(pageSize: 3);
        await index.RefreshAsync(client, TestContext.Current.CancellationToken);
        StorageFileItem[] first = index.Files.ToArray();

        (await index.LoadNextPageAsync(client, TestContext.Current.CancellationToken)).Should().BeTrue();

        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(6).Select(f => f.Id));
        index.LoadedCount.Should().Be(6);
        index.HasMore.Should().BeTrue();
        // Строки первой страницы не пересоздаются: иначе прокрутка и фокус ушли бы на догрузке.
        index.Files.Take(3).Should().Equal(first);
        client.PageRequests.Should().Equal((3, 0), (3, 3));
    }

    [Fact]
    public async Task LoadNextPageAsync_LastWindowClosesWindowAndStopsAsking()
    {
        StorageClient client = new(Window(7));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);
        await index.LoadNextPageAsync(client, ct);

        index.HasMore.Should().BeTrue();
        (await index.LoadNextPageAsync(client, ct)).Should().BeTrue();

        index.Files.Should().HaveCount(7);
        index.LoadedCount.Should().Be(7);
        index.TotalCount.Should().Be(7);
        index.HasMore.Should().BeFalse();

        // Тянуть нечего - и на сервер никто не зовётся: проверка стоит до запроса.
        (await index.LoadNextPageAsync(client, ct)).Should().BeFalse();
        client.PageRequests.Should().Equal((3, 0), (3, 3), (3, 6));
    }

    [Fact]
    public async Task LoadNextPageAsync_DropsRowsAlreadyInTheWindow()
    {
        StorageClient client = new(Window(6));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        // Сервер отстал на одну запись и прислал окно, начинающееся уже с показанного файла.
        client.PageFactory = (limit, _) => client.Page(1, 1, limit);

        (await index.LoadNextPageAsync(client, ct)).Should().BeTrue();

        index.Files.Select(f => f.Id).Should().OnlyHaveUniqueItems();
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(4).Select(f => f.Id));
        index.LoadedCount.Should().Be(4);
    }

    [Fact]
    public async Task LoadNextPageAsync_EmptyWindowWhileMoreClaimed_StopsPagination()
    {
        StorageClient client = new(Window(4));
        StorageFileIndex index = NewIndex(pageSize: 2);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        // Сервер обещает ещё, но отдать не может: пустое окно на том же смещении.
        client.PageFactory = (limit, offset) => new StorageFilePageResponse
        {
            Items = [],
            TotalCount = 99,
            Limit = limit,
            Offset = offset,
            HasMore = true,
        };

        (await index.LoadNextPageAsync(client, ct)).Should().BeFalse();

        index.HasMore.Should().BeFalse();
        index.Files.Should().HaveCount(2);

        // Окно закрыто: второй раз та же пустота не запрашивается.
        (await index.LoadNextPageAsync(client, ct)).Should().BeFalse();
        client.PageRequests.Should().HaveCount(2);
    }

    [Fact]
    public async Task LoadNextPageAsync_RegressedOffsetDoesNotRewindWindow()
    {
        StorageClient client = new(Window(9));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        // Смещение откатилось на ноль: список не должен получить первое окно второй раз.
        client.PageFactory = (limit, _) => client.Page(0, 0, limit);

        (await index.LoadNextPageAsync(client, ct)).Should().BeFalse();

        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(3).Select(f => f.Id));
        index.HasMore.Should().BeFalse();
    }

    [Fact]
    public async Task RefreshAsync_FallsBackToV1WhenServerHasNoV2()
    {
        StorageClient client = new(Window(4)) { SupportsPaging = false };
        StorageFileIndex index = NewIndex(pageSize: 3);

        await index.RefreshAsync(client, TestContext.Current.CancellationToken);

        index.Files.Select(f => f.Id).Should().Equal(client.Files.Select(f => f.Id));
        index.HasMore.Should().BeFalse();
        index.LoadedCount.Should().Be(4);
        index.TotalCount.Should().Be(4);
        client.FullListRequests.Should().Be(1);

        // Старый сервер не должен получать запрос на каждую прокрутку.
        (await index.LoadNextPageAsync(client, TestContext.Current.CancellationToken)).Should().BeFalse();
        client.PageRequests.Should().Equal((3, 0));
    }

    [Fact]
    public async Task RefreshAsync_UpdatesKnownRowsInPlaceAndDropsGoneOnes()
    {
        List<UploadFileResponse> files = Window(4);
        StorageClient client = new(files);
        StorageFileIndex index = NewIndex(pageSize: 2);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        StorageFileItem kept = index.Files[0];
        StorageFileItem gone = index.Files[1];
        files[0].Filename = "renamed.mp4";
        client.Files.Remove(gone.File);

        await index.RefreshAsync(client, ct);

        ReferenceEquals(index.Files[0], kept).Should().BeTrue();
        kept.Name.Should().Be("renamed.mp4");
        index.Files.Should().NotContain(gone);
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(2).Select(f => f.Id));
    }

    [Fact]
    public async Task RefreshAsync_KeepsPinnedRowThatFellOutOfWindow()
    {
        StorageClient client = new(Window(9));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);
        await index.LoadNextPageAsync(client, ct);

        StorageFileItem pinned = index.Files[5];
        index.Pin(pinned);

        await index.RefreshAsync(client, ct);

        index.Files.Should().Contain(pinned);
        index.FindById(pinned.Id).Should().Be(pinned);
        // Закреплённая запись старше окон, поэтому встаёт на своё место по дате - в хвост.
        index.Files.Last().Should().Be(pinned);
        index.LoadedCount.Should().Be(4);
    }

    [Fact]
    public async Task Unpin_ReleasesRowOnNextRefresh()
    {
        StorageClient client = new(Window(9));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);
        await index.LoadNextPageAsync(client, ct);

        StorageFileItem pinned = index.Files[5];
        index.Pin(pinned);
        index.Unpin(pinned);
        index.Unpin(null);

        await index.RefreshAsync(client, ct);

        index.Files.Should().NotContain(pinned);
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(3).Select(f => f.Id));
    }

    [Fact]
    public async Task MergeAsync_PutsFreshUploadOnTopAndRaisesCounters()
    {
        StorageClient client = new(Window(4));
        StorageFileIndex index = NewIndex(pageSize: 2);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        UploadFileResponse uploaded = Window(1)[0];
        uploaded.Filename = "fresh.mp4";
        uploaded.UploadDate = Epoch.AddMinutes(1);

        StorageFileItem merged = await index.MergeAsync(uploaded, ct);

        merged.File.Should().Be(uploaded);
        index.Files[0].Should().Be(merged);
        index.Files.Should().HaveCount(3);
        index.LoadedCount.Should().Be(3);
        index.TotalCount.Should().Be(5);
        index.HasMore.Should().BeTrue();
    }

    [Fact]
    public async Task MergeAsync_KnownFileUpdatesExistingRowWithoutDuplicatingIt()
    {
        StorageClient client = new(Window(4));
        StorageFileIndex index = NewIndex(pageSize: 2);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        StorageFileItem row = index.Files[1];
        UploadFileResponse refreshed = Clone(row.File);
        refreshed.Filename = "twice.mp4";

        StorageFileItem merged = await index.MergeAsync(refreshed, ct);

        merged.Should().Be(row);
        row.Name.Should().Be("twice.mp4");
        index.Files.Should().HaveCount(2);
        index.TotalCount.Should().Be(4);
    }

    [Fact]
    public async Task AdoptAsync_TakesFileOutsideWindowAndSurvivesRefresh()
    {
        StorageClient client = new(Window(9));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        UploadFileResponse outside = client.Files[7];
        StorageFileItem adopted = await index.AdoptAsync(outside, ct);

        index.Files.Should().Contain(adopted);
        // Файл в хранилище был всегда: приём по id не меняет общий счётчик.
        index.TotalCount.Should().Be(9);

        await index.RefreshAsync(client, ct);

        index.Files.Should().Contain(adopted);
        index.FindById(adopted.Id).Should().Be(adopted);
    }

    [Fact]
    public async Task RemoveAsync_DropsRowAndLowersTotalCount()
    {
        StorageClient client = new(Window(5));
        StorageFileIndex index = NewIndex(pageSize: 2);
        await index.RefreshAsync(client, TestContext.Current.CancellationToken);

        StorageFileItem victim = index.Files[0];

        (await index.RemoveAsync(victim.Id)).Should().BeTrue();

        index.Files.Should().NotContain(victim);
        index.FindById(victim.Id).Should().BeNull();
        index.TotalCount.Should().Be(4);
        index.LoadedCount.Should().Be(1);

        (await index.RemoveAsync(victim.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task RemoveAsync_LastRowMarksListEmpty()
    {
        StorageClient client = new(Window(1));
        StorageFileIndex index = NewIndex(pageSize: 5);
        await index.RefreshAsync(client, TestContext.Current.CancellationToken);

        await index.RemoveAsync(index.Files[0].Id);

        index.IsEmpty.Should().BeTrue();
        index.Files.Should().BeEmpty();
        index.HasMore.Should().BeFalse();
    }

    [Fact]
    public async Task RemoveAsync_RowInConsumedWindowShiftsWindowSoNextRowIsNotSkipped()
    {
        StorageClient client = new(Window(7));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);
        await index.LoadNextPageAsync(client, ct);

        // Удаляют файл из уже показанного окна: на сервере всё, что лежало после него, поднимается
        // на одну позицию вверх.
        StorageFileItem victim = index.Files[1];
        client.Files.Remove(victim.File);

        (await index.RemoveAsync(victim.Id)).Should().BeTrue();

        (await index.LoadNextPageAsync(client, ct)).Should().BeTrue();

        // Смещение отступило на одну запись, поэтому следующее окно начинается со строки, вставшей
        // на место удалённой, а не перепрыгивает её. Без отступа последнее окно потеряло бы запись.
        client.PageRequests.Should().Equal((3, 0), (3, 3), (3, 5));
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Select(f => f.Id));
        index.LoadedCount.Should().Be(6);
        index.TotalCount.Should().Be(6);
        index.HasMore.Should().BeFalse();
    }

    [Fact]
    public async Task RemoveAsync_RowOutsideWindowsLeavesWindowWhereItWas()
    {
        StorageClient client = new(Window(9));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        // Карточка, поднятая по идентификатору из-за пределов окна: своего места в потреблённых
        // окнах она не занимала, и отступать смещению не за что.
        StorageFileItem stray = await index.AdoptAsync(client.Files[7], ct);
        client.Files.Remove(stray.File);

        (await index.RemoveAsync(stray.Id)).Should().BeTrue();
        index.TotalCount.Should().Be(8);

        (await index.LoadNextPageAsync(client, ct)).Should().BeTrue();

        client.PageRequests.Should().Equal((3, 0), (3, 3));
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(6).Select(f => f.Id));
    }

    [Fact]
    public async Task LoadNextPageAsync_ServerFailurePropagatesAndLeavesWindowUsable()
    {
        StorageClient client = new(Window(9));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);
        StorageFileItem[] before = index.Files.ToArray();

        client.PageFactory = (_, _) => throw new HttpRequestException("сервер отвалился");
        Func<Task> act = () => index.LoadNextPageAsync(client, ct);

        await act.Should().ThrowAsync<HttpRequestException>();

        // Упавшая догрузка не откатывает показанное, не закрывает окно и не оставляет индикатор:
        // решение «показывать ли тост» остаётся за вызывающим, а список - живым.
        index.IsLoadingMore.Should().BeFalse();
        index.IsLoading.Should().BeFalse();
        index.HasMore.Should().BeTrue();
        index.Files.Should().Equal(before);
        index.LoadedCount.Should().Be(3);

        client.PageFactory = null;
        (await index.LoadNextPageAsync(client, ct)).Should().BeTrue();

        // Повтор зовётся по тому же смещению: одно неудачное окно не становится невидимым навсегда.
        client.PageRequests.Should().Equal((3, 0), (3, 3), (3, 3));
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(6).Select(f => f.Id));
    }

    [Fact]
    public async Task LoadNextPageAsync_CountsByLimitAcceptedByServerNotByOneAsked()
    {
        StorageClient client = new(Window(9));
        StorageFileIndex index = NewIndex(pageSize: 4);
        CancellationToken ct = TestContext.Current.CancellationToken;

        // Сервер зажал окно молча, без ошибки: принятое значение приходит только в ответе.
        client.PageFactory = (_, offset) => client.Page(offset, offset, 2);

        await index.RefreshAsync(client, ct);

        (await index.LoadNextPageAsync(client, ct)).Should().BeTrue();

        // Следующее окно просят по принятому размеру и считают по нему же: по запрошенному смещение
        // уехало бы вперёд быстрее содержимого, и половина перечня не показалась бы никогда.
        client.PageRequests.Should().Equal((4, 0), (2, 2));
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(4).Select(f => f.Id));
        index.LoadedCount.Should().Be(4);
        index.HasMore.Should().BeTrue();
    }

    [Fact]
    public async Task RefreshAsync_FallsBackToV1ListInServerOrder()
    {
        StorageClient client = new(Window(4)) { SupportsPaging = false };
        StorageFileIndex index = NewIndex(pageSize: 2);

        await index.RefreshAsync(client, TestContext.Current.CancellationToken);

        // Порядок целиком с сервера: клиент его не пересобирает, поэтому v1 и v2 обязаны сортироваться
        // одинаково - иначе деградация на старый сервер показала бы перечень в обратном порядке.
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Select(f => f.Id));
        index.Files.Select(f => f.File.UploadDate).Should().BeInDescendingOrder();
        index.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task LoadNextPageAsync_DoesNotOvertakeInFlightRefresh()
    {
        StorageClient client = new(Window(9));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        TaskCompletionSource<StorageFilePageResponse?> gate = new();
        client.Deferred.Enqueue(gate);
        Task refreshing = index.RefreshAsync(client, ct);

        // Догрузка не встаёт в очередь за идущим обновлением: окно как раз двигается.
        (await index.LoadNextPageAsync(client, ct)).Should().BeFalse();
        index.IsLoading.Should().BeTrue();

        gate.SetResult(client.Page(0, 0, 3));
        await refreshing;

        index.IsLoading.Should().BeFalse();
        index.IsLoadingMore.Should().BeFalse();
        client.PageRequests.Should().HaveCount(2);
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(3).Select(f => f.Id));
    }

    [Fact]
    public async Task RefreshAsync_WaitsForInFlightLoadMoreAndWins()
    {
        StorageClient client = new(Window(9));
        StorageFileIndex index = NewIndex(pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await index.RefreshAsync(client, ct);

        TaskCompletionSource<StorageFilePageResponse?> more = new();
        client.Deferred.Enqueue(more);
        Task<bool> loading = index.LoadNextPageAsync(client, ct);
        Task refreshing = index.RefreshAsync(client, ct);

        refreshing.IsCompleted.Should().BeFalse();
        more.SetResult(client.Page(3, 3, 3));

        (await loading).Should().BeTrue();
        await refreshing;

        // Обновление начинает окно заново: догрузка, дождавшаяся своей очереди, не оставляет хвоста.
        index.Files.Select(f => f.Id).Should().Equal(client.Files.Take(3).Select(f => f.Id));
        index.IsLoadingMore.Should().BeFalse();
        client.PageRequests.Should().Equal((3, 0), (3, 3), (3, 0));
    }

    [Fact]
    public async Task EveryStateChangeGoesThroughTheUiDispatcher()
    {
        StorageClient client = new(Window(6));
        CountingUi ui = new();
        StorageFileIndex index = new(ui, pageSize: 3);
        CancellationToken ct = TestContext.Current.CancellationToken;

        await index.RefreshAsync(client, ct);
        await index.LoadNextPageAsync(client, ct);

        ui.Invoked.Should().BeGreaterThan(0);
        index.Files.Should().HaveCount(6);
    }

    [Fact]
    public async Task FindDuplicate_MatchesByNameAndLengthOnly()
    {
        StorageClient client = new(Window(3));
        StorageFileIndex index = NewIndex(pageSize: 3);
        await index.RefreshAsync(client, TestContext.Current.CancellationToken);

        UploadFileResponse known = client.Files[1];
        index.FindDuplicate(known.Filename, known.Length).Should().NotBeNull();
        index.FindDuplicate(known.Filename.ToUpperInvariant(), known.Length).Should().NotBeNull();
        index.FindDuplicate(known.Filename, known.Length + 1).Should().BeNull();
        index.FindDuplicate("other.mp4", known.Length).Should().BeNull();
    }

    [Fact]
    public async Task FindById_UnknownFileIsNull()
    {
        StorageClient client = new(Window(1));
        StorageFileIndex index = NewIndex();
        await index.RefreshAsync(client, TestContext.Current.CancellationToken);

        index.FindById(Guid.NewGuid()).Should().BeNull();
        index.Files.Should().HaveCount(1);
    }

    [Fact]
    public void Constructor_And_PublicMethods_RejectNonsense()
    {
        Action noDispatcher = () => new StorageFileIndex(null!);
        noDispatcher.Should().Throw<ArgumentNullException>();

        Action emptyWindow = () => new StorageFileIndex(new CountingUi(), 0);
        emptyWindow.Should().Throw<ArgumentOutOfRangeException>();

        // Окно больше серверного потолка: сервер зажал бы его молча, и список жил бы с размером,
        // которого вызывающий не просил.
        Action oversizedWindow = () => new StorageFileIndex(new CountingUi(), StoragePageLimits.Max + 1);
        oversizedWindow.Should().Throw<ArgumentOutOfRangeException>();

        CancellationToken ct = TestContext.Current.CancellationToken;
        Action noClient = () => new StorageFileIndex(new CountingUi()).RefreshAsync(null!, ct)
            .GetAwaiter().GetResult();
        noClient.Should().Throw<ArgumentNullException>();

        Action noFile = () => new StorageFileIndex(new CountingUi()).MergeAsync(null!, ct)
            .GetAwaiter().GetResult();
        noFile.Should().Throw<ArgumentNullException>();
    }

    // ---- помощники -------------------------------------------------------

    private static StorageFileIndex NewIndex(int pageSize = 3) => new(new CountingUi(), pageSize);

    /// <summary>Перечень в серверном порядке: строка 0 - самая свежая, каждая следующая старше на минуту.</summary>
    private static List<UploadFileResponse> Window(int count) =>
        [.. Enumerable.Range(0, count).Select(Row)];

    private static UploadFileResponse Row(int ordinal) => new()
    {
        Id = Guid.NewGuid(),
        Filename = $"file-{ordinal:D2}.mp4",
        MimeType = "video/mp4",
        Length = 1024L * (ordinal + 1),
        UploadDate = Epoch.AddMinutes(-ordinal),
        MediaInfo = new MediaInfoResponse
        {
            Format = "MP4",
            Bitrate = "4.5 Mbps",
            DurationMs = 60_000,
            Streams =
            [
                new VideoStreamInfoResponse
                {
                    Width = 1920,
                    Height = 1080,
                    Fps = 25,
                    Codec = CodecType.H264,
                    BitRate = 4_500_000,
                    DurationMs = 60_000,
                },
            ],
        },
    };

    private static UploadFileResponse Clone(UploadFileResponse file) => new()
    {
        Id = file.Id,
        Filename = file.Filename,
        MimeType = file.MimeType,
        Length = file.Length,
        UploadDate = file.UploadDate,
        MediaInfo = file.MediaInfo,
    };

    /// <summary>Диспетчер, исполняющий всё на месте: тест видит результат сразу после <c>await</c>.</summary>
    private sealed class CountingUi : IUiDispatcher
    {
        public int Invoked { get; private set; }

        public void Post(Action action)
        {
            ++Invoked;
            action();
        }

        public Task InvokeAsync(Action action)
        {
            ++Invoked;
            action();
            return Task.CompletedTask;
        }
    }

    /// <summary>Клиент, знающий только хранилище: остальное в этих тестах не вызывается никогда.</summary>
    private sealed class StorageClient(List<UploadFileResponse> files) : INtStreamerClient
    {
        public List<UploadFileResponse> Files { get; } = files;

        /// <summary>False - сервер не знает v2 и отвечает на страницу 404 (null).</summary>
        public bool SupportsPaging { get; set; } = true;

        /// <summary>Подмена страницы: ломает контракт так, как его может сломать живой сервер.</summary>
        public Func<int, int, StorageFilePageResponse>? PageFactory { get; set; }

        /// <summary>Очередь отложенных ответов: следующее окно уедет в ожидание, а не в результат.</summary>
        public Queue<TaskCompletionSource<StorageFilePageResponse?>> Deferred { get; } = [];

        /// <summary>Все запросы окон: (limit, offset) в порядке обращения.</summary>
        public List<(int Limit, int Offset)> PageRequests { get; } = [];

        public int FullListRequests { get; private set; }

        public Task<StorageFilePageResponse?> GetStorageFilesPageAsync(
            int limit = StoragePageLimits.Default, int offset = 0, CancellationToken ct = default)
        {
            PageRequests.Add((limit, offset));

            if (Deferred.Count > 0)
            {
                return Deferred.Dequeue().Task;
            }

            if (!SupportsPaging)
            {
                return Task.FromResult<StorageFilePageResponse?>(null);
            }

            return Task.FromResult<StorageFilePageResponse?>(PageFactory is null
                ? Page(offset, offset, limit)
                : PageFactory(limit, offset));
        }

        public Task<StorageFilePageResponse?> SearchStorageFilesPageAsync(
            string search, int limit = StoragePageLimits.Default, int offset = 0, CancellationToken ct = default)
        {
            if (!SupportsPaging)
                return Task.FromResult<StorageFilePageResponse?>(null);
            var matches = Files.Where(file => file.Filename.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
            var items = matches.Skip(offset).Take(limit).ToList();
            return Task.FromResult<StorageFilePageResponse?>(new StorageFilePageResponse
            {
                Items = items,
                TotalCount = matches.Count,
                Limit = limit,
                Offset = offset,
                Search = search,
                HasMore = offset + items.Count < matches.Count
            });
        }

        /// <summary>Страница в серверном порядке: окно [start, start + limit) при общем числе записей в списке.</summary>
        public StorageFilePageResponse Page(int start, int acceptedOffset, int limit)
        {
            List<UploadFileResponse> items = Files.Skip(start).Take(limit).ToList();
            return new StorageFilePageResponse
            {
                Items = items,
                TotalCount = Files.Count,
                Limit = limit,
                Offset = acceptedOffset,
                HasMore = start + items.Count < Files.Count,
            };
        }

        public Task<IReadOnlyList<UploadFileResponse>> GetStorageFilesAsync(CancellationToken ct = default)
        {
            ++FullListRequests;
            return Task.FromResult<IReadOnlyList<UploadFileResponse>>(Files.ToList());
        }

        public Task<UploadFileResponse?> GetStorageFileAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(Files.FirstOrDefault(f => f.Id == id));

        public Task<byte[]?> GetStorageThumbnailAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult<byte[]?>(null);

        public Task<bool> CheckStorageFileDownloadAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(Files.Any(file => file.Id == id));

        public Task<bool> DeleteStorageFileAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(Files.RemoveAll(f => f.Id == id) > 0);

        public Task<UploadFileResponse> UploadStorageFileAsync(
            string filename, byte[] content, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<UploadFileResponse> UploadStorageFileAsync(
            string filename, Stream content, long length, IProgress<double>? progress = null,
            CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ServerInfoResponse> GetServerInfoAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ServerEndpointsResponse> GetServerEndpointsAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ServerEndpointsResponse> ChangeServerEndpointsAsync(
            ServerEndpointsRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ChannelInfoResponse>> GetChannelsAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ChannelInfoResponse?> GetChannelAsync(string path, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<PlaybackOptionsResponse?> GetPlaybackOptionsAsync(string path, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ChannelInfoResponse> AddSourceAsync(SourceConfig request, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ChannelInfoResponse?> UpdateSourceAsync(
            string path, SourceConfig request, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<bool> EnableChannelAsync(string path, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<bool> DisableChannelAsync(string path, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<bool> RemoveSourceAsync(string path, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ServerMetricsResponse> GetServerMetricsAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<ChannelMetricsResponse?> GetChannelMetricsAsync(string path, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<SystemMetricsResponse> GetSystemMetricsAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<CaptureDeviceResponse>> GetDevicesAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<CaptureDeviceDetailsResponse?> GetDeviceAsync(string id, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<byte[]?> GetDeviceSnapshotAsync(string id, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
