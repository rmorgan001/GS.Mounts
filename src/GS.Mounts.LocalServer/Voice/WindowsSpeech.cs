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
    private const long RetryAfterMs = 60_000;

    private readonly Lock _gate = new();
    private SpeechSynthesizer? _synthesizer;
    private int _waiting;
    private string _usual = "";
    private long _failedAt = long.MinValue / 2;

    /// <inheritdoc />
    public IReadOnlyList<string> Voices()
    {
        // Listing needs no sound device, so a computer without one still offers its voices.
        using var listing = new SpeechSynthesizer();
        return Installed(listing);
    }

    // Each once: Windows lists a voice for each place it keeps it.
    private static string[] Installed(SpeechSynthesizer synthesizer) =>
    [
        .. synthesizer.GetInstalledVoices().Where(v => v.Enabled).Select(v => v.VoiceInfo.Name).OfType<string>()
            .Distinct()
    ];

    /// <inheritdoc />
    public void Say(string text, string voice, int volume)
    {
        lock (_gate)
        {
            var synthesizer = Synthesizer;
            var installed = Installed(synthesizer);
            var chosen = Choose(voice, installed, _usual);
            if (chosen.Length > 0 && synthesizer.Voice.Name != chosen) synthesizer.SelectVoice(chosen);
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

    /// <summary>The voice to speak with: the one wanted if it is there, otherwise the computer's usual one.</summary>
    internal static string Choose(string wanted, IReadOnlyList<string> installed, string usual) =>
        wanted.Length > 0 && installed.Contains(wanted) ? wanted : usual;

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
                // Those cancelled were taken off the count when they were cancelled.
                if (!e.Cancelled && Interlocked.Decrement(ref _waiting) < 0) Volatile.Write(ref _waiting, 0);
            };
            return _synthesizer = made;
        }
    }
}
