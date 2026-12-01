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
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Runs components as a page would, with their disposals and after-render work, which the HTML renderer leaves out.
/// It draws nothing: tests watch what the components do.
/// </summary>
#pragma warning disable BL0006 // The render tree types are for renderers, which this is.
public sealed class TestRenderer(IServiceProvider services)
    : Renderer(services, services.GetRequiredService<ILoggerFactory>())
{
    private sealed class Host : IComponent
    {
        private RenderHandle _handle;
        public RenderFragment Content { get; set; } = _ => { };
        public void Attach(RenderHandle handle) => _handle = handle;
        public Task SetParametersAsync(ParameterView parameters) => Task.CompletedTask;
        public void Draw() => _handle.Render(Content);
    }

    private Host? _host;

    public List<Exception> Failures { get; } = [];

    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

    /// <summary>Draws the content, or draws it again with every parameter given anew.</summary>
    public Task Show(RenderFragment content) => Dispatcher.InvokeAsync(() =>
    {
        if (_host is null)
        {
            _host = new Host();
            AssignRootComponentId(_host);
        }
        _host.Content = content;
        _host.Draw();
    });

    protected override void HandleException(Exception exception) => Failures.Add(exception);

    protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
}
