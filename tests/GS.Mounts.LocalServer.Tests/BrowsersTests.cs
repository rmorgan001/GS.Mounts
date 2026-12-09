// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The program is found in the command Windows registers for a browser.</summary>
public sealed class BrowsersTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\Mozilla Firefox\\firefox.exe\"", "C:\\Program Files\\Mozilla Firefox\\firefox.exe")]
    [InlineData("\"C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe\" --flag", "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe")]
    [InlineData("C:\\Browsers\\brave.exe --incognito", "C:\\Browsers\\brave.exe")]
    [InlineData("C:\\Browsers\\brave.exe", "C:\\Browsers\\brave.exe")]
    public void The_program_is_taken_from_the_command(string command, string expected) =>
        Browsers.ProgramOf(command).ShouldBe(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("\"")]
    public void Nothing_is_taken_from_an_empty_or_broken_command(string? command) =>
        Browsers.ProgramOf(command).ShouldBeNull();
}
