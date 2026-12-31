// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A browser that runs no script and answers nothing.</summary>
internal sealed class NoScript : IJSRuntime
{
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

    public ValueTask<TValue> InvokeAsync<TValue>(
        string identifier, CancellationToken cancellationToken, object?[]? args) => default;
}

/// <summary>A page that stays at one address of the server.</summary>
internal sealed class FixedPage : NavigationManager
{
    public FixedPage(string path = "") => Initialize("http://localhost:5050/", "http://localhost:5050/" + path);

    protected override void NavigateToCore(string uri, NavigationOptions options) { }
}

/// <summary>The repository the tests were built in, for tests that read its files.</summary>
internal static class Repository
{
    /// <summary>The folder of the solution.</summary>
    public static string Root { get; } = Find();

    private static string Find()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "GS.Mounts.sln"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("The solution folder was not found");
    }
}
