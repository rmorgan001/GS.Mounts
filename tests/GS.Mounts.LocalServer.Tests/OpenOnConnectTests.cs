// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Hosting;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A connected mount opens the pages only if the person wants that and nothing is on them.</summary>
public sealed class OpenOnConnectTests
{
    private readonly FakeTimeProvider _time = new();
    private OpenChoice _choice = OpenChoice.Desktop;
    private bool _pagesOpen;
    private bool _windowRunning;
    private int _windows;
    private int _browsers;

    private OpenOnConnect Make() => new(() => _choice, () => _pagesOpen, () => _windowRunning,
        () => _windows++, () => _browsers++, _time);

    [Fact]
    public void The_window_opens_when_chosen()
    {
        Make().MountConnected();

        (_windows, _browsers).ShouldBe((1, 0));
    }

    [Fact]
    public void The_browser_opens_when_chosen()
    {
        _choice = OpenChoice.Browser;

        Make().MountConnected();

        (_windows, _browsers).ShouldBe((0, 1));
    }

    [Fact]
    public void Nothing_opens_when_chosen()
    {
        _choice = OpenChoice.None;

        Make().MountConnected();

        (_windows, _browsers).ShouldBe((0, 0));
    }

    [Fact]
    public void Nothing_opens_while_a_page_is_open()
    {
        _pagesOpen = true;

        Make().MountConnected();

        (_windows, _browsers).ShouldBe((0, 0));
    }

    [Fact]
    public void Nothing_opens_while_the_window_is_running()
    {
        _windowRunning = true;

        Make().MountConnected();

        (_windows, _browsers).ShouldBe((0, 0));
    }

    [Fact]
    public void A_second_mount_at_once_does_not_open_a_second_window()
    {
        var opener = Make();

        opener.MountConnected();
        _time.Advance(TimeSpan.FromSeconds(5));
        opener.MountConnected();

        _windows.ShouldBe(1);
    }

    [Fact]
    public void A_later_connection_opens_again_if_the_window_was_closed()
    {
        var opener = Make();

        opener.MountConnected();
        _time.Advance(OpenOnConnect.Settle + TimeSpan.FromSeconds(1));
        opener.MountConnected();

        _windows.ShouldBe(2);
    }
}
