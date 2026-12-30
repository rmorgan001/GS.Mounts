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
using Microsoft.JSInterop;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Runs components as a page would, with their disposals and after-render work, which the HTML renderer leaves out.
/// It draws nothing: tests watch what the components do, read the page as it now stands, and press its buttons.
/// </summary>
#pragma warning disable BL0006 // The render tree types are for renderers, which this is.
public sealed class TestRenderer : Renderer
{
    public TestRenderer(IServiceProvider services) : base(services, services.GetRequiredService<ILoggerFactory>())
    {
        // For a page that gives an element the keyboard.
        if (services.GetService<IJSRuntime>() is { } script)
            ElementReferenceContext = new WebElementReferenceContext(script);
    }

    private sealed class Host : IComponent
    {
        private RenderHandle _handle;
        public RenderFragment Content { get; set; } = _ => { };
        public void Attach(RenderHandle handle) => _handle = handle;
        public Task SetParametersAsync(ParameterView parameters) => Task.CompletedTask;
        public void Draw() => _handle.Render(Content);
    }

    /// <summary>An element of the page as it now stands.</summary>
    /// <param name="Name">Its tag.</param>
    /// <param name="Attributes">Its attributes; one that is only present has an empty value.</param>
    /// <param name="Handlers">What it listens for, such as onclick.</param>
    /// <param name="Inner">What is inside it, as markup.</param>
    public sealed record Element(
        string Name, IReadOnlyDictionary<string, string> Attributes, IReadOnlyDictionary<string, ulong> Handlers, string Inner)
    {
        /// <summary>Whether it has a class among its classes.</summary>
        public bool Is(string name) => Attributes.GetValueOrDefault("class", "").Split(' ').Contains(name);

        /// <summary>An attribute's value, or null when it has none.</summary>
        public string? this[string attribute] => Attributes.GetValueOrDefault(attribute);
    }

    private Host? _host;
    private int _root;

    /// <summary>The page as it now stands: its markup, its elements in the order they are met, and its components.</summary>
    public Task<(string Html, IReadOnlyList<Element> Elements, IReadOnlyList<IComponent> Components)> Read() =>
        Dispatcher.InvokeAsync(Now);

    private (string Html, IReadOnlyList<Element> Elements, IReadOnlyList<IComponent> Components) Now()
    {
        var html = new System.Text.StringBuilder();
        var elements = new List<Element>();
        var components = new List<IComponent>();
        if (_host is not null) Walk(_root, html, elements, components);
        return (html.ToString(), elements, components);
    }

    /// <summary>The first component of a kind on the page.</summary>
    public async Task<T> Find<T>() where T : IComponent => (await Read()).Components.OfType<T>().First();

    /// <summary>Does what the browser does when an element is pressed, or another event of it happens.</summary>
    public Task Fire(Element element, string name = "onclick", EventArgs? args = null) => Dispatcher.InvokeAsync(() =>
        DispatchEventAsync(element.Handlers[name], new EventFieldInfo(), args ?? new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));

    /// <summary>
    /// Finds an element on the page as it now stands and does what the browser does when it is pressed, or another
    /// event of it happens, with no drawing in between. A page that draws itself again on a timer may give its buttons
    /// new handlers each time, and a press on an element read before that finds none.
    /// </summary>
    public Task Press(
        Func<IReadOnlyList<Element>, Element> find, string name = "onclick", EventArgs? args = null) =>
        Dispatcher.InvokeAsync(() => Fire(find(Now().Elements), name, args));

    private void Walk(int component, System.Text.StringBuilder html, List<Element> elements, List<IComponent> components)
    {
        var frames = GetCurrentRenderTreeFrames(component);
        Walk(frames.Array, 0, frames.Count, html, elements, components);
    }

    private void Walk(
        RenderTreeFrame[] frames, int from, int to, System.Text.StringBuilder html, List<Element> elements,
        List<IComponent> components)
    {
        for (var i = from; i < to;)
        {
            var frame = frames[i];
            switch (frame.FrameType)
            {
                case RenderTreeFrameType.Element:
                    var end = i + frame.ElementSubtreeLength;
                    var attributes = new Dictionary<string, string>();
                    var handlers = new Dictionary<string, ulong>();
                    var next = i + 1;
                    for (; next < end && frames[next].FrameType == RenderTreeFrameType.Attribute; next++)
                    {
                        var attribute = frames[next];
                        if (attribute.AttributeEventHandlerId != 0) handlers[attribute.AttributeName] = attribute.AttributeEventHandlerId;
                        else if (attribute.AttributeValue is bool on)
                        {
                            if (on) attributes[attribute.AttributeName] = "";
                        }
                        else if (attribute.AttributeValue is { } value) attributes[attribute.AttributeName] = value.ToString() ?? "";
                    }
                    var at = elements.Count;
                    elements.Add(null!);
                    var inner = new System.Text.StringBuilder();
                    Walk(frames, next, end, inner, elements, components);
                    elements[at] = new Element(frame.ElementName, attributes, handlers, inner.ToString());
                    html.Append('<').Append(frame.ElementName);
                    foreach (var (name, value) in attributes) html.Append(' ').Append(name).Append("=\"").Append(value).Append('"');
                    html.Append('>').Append(inner).Append("</").Append(frame.ElementName).Append('>');
                    i = end;
                    break;
                case RenderTreeFrameType.Text:
                    html.Append(frame.TextContent);
                    i++;
                    break;
                case RenderTreeFrameType.Markup:
                    html.Append(frame.MarkupContent);
                    i++;
                    break;
                case RenderTreeFrameType.Component:
                    components.Add(frame.Component);
                    Walk(frame.ComponentId, html, elements, components);
                    i += frame.ComponentSubtreeLength;
                    break;
                case RenderTreeFrameType.Region:
                    Walk(frames, i + 1, i + frame.RegionSubtreeLength, html, elements, components);
                    i += frame.RegionSubtreeLength;
                    break;
                default:
                    i++;
                    break;
            }
        }
    }

    public List<Exception> Failures { get; } = [];

    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

    /// <summary>Draws the content, or draws it again with every parameter given anew.</summary>
    public Task Show(RenderFragment content) => Dispatcher.InvokeAsync(() =>
    {
        if (_host is null)
        {
            _host = new Host();
            _root = AssignRootComponentId(_host);
        }
        _host.Content = content;
        _host.Draw();
    });

    protected override void HandleException(Exception exception) => Failures.Add(exception);

    /// <summary>Set to hold back the word that a drawing has arrived, as a browser's comes after it was sent.</summary>
    public Task Arrives { get; set; } = Task.CompletedTask;

    protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Arrives;
}
