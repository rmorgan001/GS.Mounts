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
using System.Security;
using System.Speech.Synthesis;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.LocalServer.Voice;

/// <summary>Windows' speech synthesiser (as GSServer Synthesizer).</summary>
public sealed class WindowsSpeech : ISpeech, IDisposable
{
    // Beyond this many waiting, what is old is no longer news.
    private const int MostWaiting = 4;
    private const long RetryAfterMs = 60_000;

    private readonly Lock _gate = new();
    private SpeechSynthesizer? _synthesizer;
    private bool _disposed;
    // What is being said or waits to be, oldest first; locked on itself, as the synthesiser reports from elsewhere.
    private readonly List<(Prompt Prompt, bool Urgent)> _waiting = [];
    private string _usual = "";
    private long _failedAt = long.MinValue / 2;

    /// <inheritdoc />
    public IReadOnlyList<string> Voices()
    {
        // Listing needs no sound device, so a computer without one still offers its voices.
        using var listing = new SpeechSynthesizer();
        return Installed(listing);
    }

    private static string[] Installed(SpeechSynthesizer synthesizer) =>
        Listed(synthesizer.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name));

    /// <summary>The names to offer, each once: Windows lists a voice for each place it keeps it.</summary>
    internal static string[] Listed(IEnumerable<string?> names) => [.. names.OfType<string>().Distinct()];

    /// <inheritdoc />
    public void Say(string text, string voice, int volume) => Speak(text, voice, volume, urgent: false);

    /// <inheritdoc />
    public void SayUrgent(string text, string voice, int volume) => Speak(text, voice, volume, urgent: true);

    /// <inheritdoc />
    public void Silence()
    {
        lock (_gate)
        {
            // Nothing has been said if no synthesiser was ever made: it is not made just to be silenced.
            if (_disposed || _synthesizer is not { } synthesizer) return;
            lock (_waiting) _waiting.Clear();
            synthesizer.SpeakAsyncCancelAll();
        }
    }

    private void Speak(string text, string voice, int volume, bool urgent)
    {
        lock (_gate)
        {
            // A synthesiser made now would never be closed.
            if (_disposed) return;
            var synthesizer = Synthesizer;
            var installed = Installed(synthesizer);
            var chosen = Choose(voice, installed, _usual);
            var culture = synthesizer.GetInstalledVoices()
                .FirstOrDefault(v => v.VoiceInfo.Name == chosen)?.VoiceInfo.Culture?.Name ?? "en-US";
            // The synthesiser is one for all mounts: what belongs to one announcement is written into it.
            var prompt = new Prompt(Ssml(text, chosen, culture, volume), SynthesisTextFormat.Ssml);
            Prompt[] old = [];
            lock (_waiting)
            {
                if (_waiting.Count >= MostWaiting)
                {
                    old = [.. Dropped(_waiting)];
                    _waiting.RemoveAll(w => old.Contains(w.Prompt));
                }
                _waiting.Add((prompt, urgent));
            }
            foreach (var dropped in old) synthesizer.SpeakAsyncCancel(dropped);
            synthesizer.SpeakAsync(prompt);
        }
    }

    /// <summary>
    /// What gives way when too much waits: everything that is not urgent, or the oldest if all of it is.
    /// </summary>
    internal static IReadOnlyList<T> Dropped<T>(IReadOnlyList<(T Item, bool Urgent)> waiting)
    {
        var usual = waiting.Where(w => !w.Urgent).Select(w => w.Item).ToList();
        return usual.Count > 0 || waiting.Count == 0 ? usual : [waiting[0].Item];
    }

    /// <summary>Words as speech markup, carrying their own voice and volume (0 to 100).</summary>
    internal static string Ssml(string text, string voice, string culture, int volume)
    {
        var said = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"<prosody volume=\"{Math.Clamp(volume, 0, 100)}\">{SecurityElement.Escape(text)}</prosody>");
        if (voice.Length > 0) said = $"<voice name=\"{SecurityElement.Escape(voice)}\">{said}</voice>";
        return "<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" "
               + $"xml:lang=\"{culture}\">{said}</speak>";
    }

    /// <summary>The voice to speak with: the one wanted if it is there, otherwise the computer's usual one.</summary>
    internal static string Choose(string wanted, IReadOnlyList<string> installed, string usual) =>
        wanted.Length > 0 && installed.Contains(wanted) ? wanted : usual;

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _synthesizer?.Dispose();
            _synthesizer = null;
        }
    }

    // Made when first wanted: a computer may have no sound at all.
    private SpeechSynthesizer Synthesizer
    {
        get
        {
            if (_synthesizer is not null) return _synthesizer;
            // A computer without sound is not asked again for every announcement.
            if (Environment.TickCount64 - _failedAt < RetryAfterMs)
                throw new InvalidOperationException("Speech is not available on this computer");
            var made = new SpeechSynthesizer();
            try
            {
                made.SetOutputToDefaultAudioDevice();
                _usual = made.Voice.Name ?? "";
            }
            catch
            {
                made.Dispose();
                _failedAt = Environment.TickCount64;
                throw;
            }
            made.SpeakCompleted += (_, e) =>
            {
                // Those cancelled were taken off the list when they were cancelled.
                lock (_waiting) _waiting.RemoveAll(w => w.Prompt == e.Prompt);
            };
            return _synthesizer = made;
        }
    }
}
