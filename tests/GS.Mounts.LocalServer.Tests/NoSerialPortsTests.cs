/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using System.Net;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The GPS dialog on a computer with no serial port says so.</summary>
public sealed class NoSerialPortsTests
{
    private sealed class Receiver(Func<IReadOnlyList<string>> ports) : IGpsReader
    {
        public IReadOnlyList<string> Ports() => ports();

        public Task<GpsFix> ReadAsync(GpsRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private static async Task<string> Drawn(GpsViewModel view)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        return WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<GpsDialog>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["View"] = view }))).ToHtmlString()));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_dialog_says_when_there_are_none(int ports, bool says)
    {
        var view = new GpsViewModel(new Receiver(() => [.. Enumerable.Repeat("COM3", ports)]));
        view.Open();

        (await Drawn(view)).Contains("No serial ports found").ShouldBe(says);
    }

    [Fact]
    public async Task It_still_says_so_after_a_read_is_tried()
    {
        var view = new GpsViewModel(new Receiver(() => []));
        view.Open();

        await view.RetrieveAsync();

        (await Drawn(view)).ShouldContain("No serial ports found");
    }

    // Not knowing is not the same as there being none.
    [Fact]
    public async Task A_list_that_cannot_be_had_shows_only_why()
    {
        var view = new GpsViewModel(new Receiver(() => throw new IOException("The ports cannot be listed")));
        view.Open();

        var page = await Drawn(view);

        page.ShouldContain("The ports cannot be listed");
        page.ShouldNotContain("No serial ports found");
    }
}
