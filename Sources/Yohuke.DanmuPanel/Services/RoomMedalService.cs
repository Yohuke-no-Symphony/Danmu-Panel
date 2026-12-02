using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Yohuke.DanmuPanel.Models.Workspace;

namespace Yohuke.DanmuPanel.Services;

internal sealed class RoomMedalService(string directory, HttpClient? httpClient = null, TimeProvider? timeProvider = null)
    : IRoomMedalService, IAsyncDisposable
{
    private static readonly TimeSpan FRESH_DURATION = TimeSpan.FromHours(1);
    private static readonly TimeSpan RETRY_DELAY = TimeSpan.FromSeconds(30);
    private readonly string snapshotPath = Path.GetFullPath(Path.Combine(directory, "room-medals.json"));
    private readonly BilibiliApi api = new("", httpClient: httpClient);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly CancellationTokenSource lifetime = new();
    private readonly object syncRoot = new();
    private readonly Dictionary<long, RoomMedalInfo> rooms = [];
    private readonly Dictionary<long, Task> refreshes = [];
    private readonly Dictionary<long, DateTimeOffset> nextRefresh = [];
    private bool loaded;
    private bool dirty;
    private Task? disposal;

    /// <inheritdoc />
    public RoomMedalInfo? GetCached(string roomId)
    {
        if (!TryReadId(roomId, out var id))
        {
            return null;
        }
        lock (syncRoot)
        {
            ObjectDisposedException.ThrowIf(disposal is not null, this);
            LoadSnapshot();
            return FindRoom(id);
        }
    }

    /// <inheritdoc />
    public async Task<RoomMedalInfo?> RefreshAsync(string roomId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryReadId(roomId, out var id))
        {
            return null;
        }
        Task refresh;
        lock (syncRoot)
        {
            ObjectDisposedException.ThrowIf(disposal is not null, this);
            LoadSnapshot();
            var cached = FindRoom(id);
            var key = cached?.RoomId ?? id;
            if (nextRefresh.TryGetValue(key, out var due) && clock.GetUtcNow() < due)
            {
                return cached;
            }
            if (!refreshes.TryGetValue(key, out refresh!))
            {
                refresh = Task.Run(() => RefreshRoomAsync(id, key));
                refreshes.Add(key, refresh);
            }
        }
        await refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
        lock (syncRoot)
        {
            return FindRoom(id);
        }
    }

    private async Task RefreshRoomAsync(long requestedId, long key)
    {
        try
        {
            var data = await QueryRoomAsync(requestedId, lifetime.Token).ConfigureAwait(false);
            lock (syncRoot)
            {
                lifetime.Token.ThrowIfCancellationRequested();
                if (data?.RoomInfo is not { RoomId: > 0, Uid: > 0 } room ||
                    (room.RoomId != requestedId && room.ShortId != requestedId))
                {
                    nextRefresh[key] = clock.GetUtcNow() + RETRY_DELAY;
                    return;
                }
                var name = data.AnchorInfo?.MedalName;
                nextRefresh[room.RoomId] = clock.GetUtcNow() + (name is null ? RETRY_DELAY : FRESH_DURATION);
                var previous = rooms.GetValueOrDefault(room.RoomId);
                var medalName = name ?? (previous?.OwnerUid == room.Uid ? previous.MedalName : "");
                var info = new RoomMedalInfo(room.RoomId, Math.Max(0, room.ShortId), room.Uid, medalName);
                if (StoreRoom(info))
                {
                    dirty = true;
                }
                if (dirty)
                {
                    SaveSnapshot();
                }
            }
        }
        finally
        {
            lock (syncRoot)
            {
                refreshes.Remove(key);
            }
        }
    }

    private async Task<BilibiliRoomInfoData?> QueryRoomAsync(long requestedId, CancellationToken cancellationToken)
    {
        try
        {
            var response = await api.GetRoomInfoAsync(requestedId, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.Code == 0 ? response.Data : null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or Newtonsoft.Json.JsonException)
        {
            Trace.TraceWarning("Room medal lookup failed for {0}: {1}", requestedId, error.GetType().Name);
            return null;
        }
    }

    private static bool TryReadId(string roomId, out long id)
    {
        return long.TryParse(roomId, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
    }

    private RoomMedalInfo? FindRoom(long id)
    {
        return rooms.GetValueOrDefault(id) ?? rooms.Values.FirstOrDefault(room => room.ShortRoomId == id);
    }

    private bool StoreRoom(RoomMedalInfo room)
    {
        if (rooms.GetValueOrDefault(room.RoomId) == room)
        {
            return false;
        }
        if (room.ShortRoomId > 0 && rooms.Values.FirstOrDefault(candidate =>
                candidate.RoomId != room.RoomId && candidate.ShortRoomId == room.ShortRoomId) is { } previous)
        {
            rooms[previous.RoomId] = previous with { ShortRoomId = 0 };
        }
        rooms[room.RoomId] = room;
        return true;
    }

    private void LoadSnapshot()
    {
        if (loaded)
        {
            return;
        }
        loaded = true;
        try
        {
            if (File.Exists(snapshotPath))
            {
                using var stream = File.OpenRead(snapshotPath);
                var saved = JsonSerializer.Deserialize<RoomMedalInfo[]>(stream);
                foreach (var room in saved ?? [])
                {
                    if (room is { RoomId: > 0, ShortRoomId: >= 0, OwnerUid: > 0, MedalName: not null })
                    {
                        StoreRoom(room);
                    }
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Room medal data could not be read: {0}", error.GetType().Name);
        }
    }

    private void SaveSnapshot()
    {
        var temporary = snapshotPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(snapshotPath)!);
                using (var stream = File.OpenWrite(temporary))
                {
                    JsonSerializer.Serialize(stream, rooms.Values);
                    stream.Flush(true);
                }
                File.Move(temporary, snapshotPath, overwrite: true);
                dirty = false;
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Room medal data could not be saved: {0}", error.GetType().Name);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (syncRoot)
        {
            disposal ??= DisposePendingAsync(refreshes.Values.ToArray());
            return new(disposal);
        }
    }

    private async Task DisposePendingAsync(Task[] pending)
    {
        await lifetime.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(pending).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        finally
        {
            api.Dispose();
            lifetime.Dispose();
        }
    }
}
