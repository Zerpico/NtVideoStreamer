using System.Collections.Generic;
using System.Linq;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.Models.Navigation;

namespace NtStreamer.Client.Core.Services;

/// <summary>Back and forward stacks of the in-app navigation.</summary>
internal sealed class NavigationHistory
{
    private readonly Stack<NavigationEntry> _back = new();
    private readonly Stack<NavigationEntry> _forward = new();

    public bool CanGoBack => _back.Count > 0;

    public bool CanGoForward => _forward.Count > 0;

    /// <summary>A new page is opened: the current one goes back, the forward history is dropped.</summary>
    public void Push(NavigationEntry? current)
    {
        if (current is { } entry)
            _back.Push(entry);
        _forward.Clear();
    }

    /// <summary>
    /// Drops the forward history without pushing anything back: the page the user is on is being
    /// replaced, so it leaves the history instead of joining it.
    /// </summary>
    public void ClearForward() => _forward.Clear();

    public bool TryGoBack(NavigationEntry? current, out NavigationEntry entry) => TryMove(_back, _forward, current, out entry);

    public bool TryGoForward(NavigationEntry? current, out NavigationEntry entry) => TryMove(_forward, _back, current, out entry);

    /// <summary>Drops the entries of a removed server.</summary>
    public void Remove(ServerSession server)
    {
        Remove(_back, server);
        Remove(_forward, server);
    }

    private static bool TryMove(Stack<NavigationEntry> from, Stack<NavigationEntry> to, NavigationEntry? current, out NavigationEntry entry)
    {
        if (!from.TryPop(out entry))
            return false;

        if (current is { } previous)
        {
            to.Push(previous);
        }

        return true;
    }

    private static void Remove(Stack<NavigationEntry> stack, ServerSession server)
    {
        // Stack enumerates from the top; push back from the bottom to keep the order.
        var kept = stack.Where(e => e.Server != server).Reverse().ToArray();
        stack.Clear();
        foreach (var entry in kept)
            stack.Push(entry);
    }
}
