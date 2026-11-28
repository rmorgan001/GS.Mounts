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
using System.Speech.Synthesis;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.LocalServer.Voice;

/// <summary>Windows' speech synthesiser (as GSServer Synthesizer).</summary>
public sealed class WindowsSpeech : ISpeech, IDisposable
{
    // Beyond this many waiting, what is old is no longer news.
    private const int MostWaiting = 4;

    private readonly Lock _gate = new();
    private SpeechSynthesizer? _synthesizer;
    private int _waiting;

    /// <inheritdoc />
    public IReadOnlyList<string> Voices()
    {
        lock (_gate)
            return [.. Synthesizer.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name).OfType<string>()];
    }

    /// <inheritdoc />
    public void Say(string text, string voice, int volume)
    {
        lock (_gate)
        {
            var synthesizer = Synthesizer;
            if (voice.Length > 0 && synthesizer.Voice.Name != voice) synthesizer.SelectVoice(voice);
            synthesizer.Volume = Math.Clamp(volume, 0, 100);
            if (Volatile.Read(ref _waiting) >= MostWaiting)
            {
                synthesizer.SpeakAsyncCancelAll();
                Volatile.Write(ref _waiting, 0);
            }
            Interlocked.Increment(ref _waiting);
            synthesizer.SpeakAsync(text);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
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
            var made = new SpeechSynthesizer();
            made.SetOutputToDefaultAudioDevice();
            made.SpeakCompleted += (_, _) =>
            {
                if (Interlocked.Decrement(ref _waiting) < 0) Volatile.Write(ref _waiting, 0);
            };
            return _synthesizer = made;
        }
    }
}
