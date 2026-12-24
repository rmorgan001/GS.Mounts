/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
using GS.Mounts.Desktop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a pop-out window of the desktop app does with a page it asks for.</summary>
public sealed class DesktopPopOutTests
{
    [Theory]
    [InlineData("http://localhost:5050/notices", true)]
    [InlineData("http://localhost:5050/notices/", true)]
    [InlineData("http://localhost:5050/notices?slot=2", true)]
    [InlineData("http://localhost:5050/mount/1/charts", false)]
    [InlineData("http://localhost:5050/help", false)]
    [InlineData("http://localhost:5050/", false)]
    public void The_notices_go_to_the_main_window_and_other_pages_to_a_window_of_their_own(string page, bool main) =>
        ServerWindow.IsNotices(new Uri(page)).ShouldBe(main);
}
