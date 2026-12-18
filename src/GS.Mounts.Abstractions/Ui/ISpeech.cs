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
namespace GS.Mounts.Abstractions.Ui;

/// <summary>The speakers of the server's computer.</summary>
public interface ISpeech
{
    /// <summary>The names of the installed voices.</summary>
    IReadOnlyList<string> Voices();

    /// <summary>Queues words to be spoken and returns at once.</summary>
    /// <param name="text">What to say.</param>
    /// <param name="voice">An installed voice's name, or empty for the computer's usual one.</param>
    /// <param name="volume">0 to 100.</param>
    void Say(string text, string voice, int volume);

    /// <summary>The same for words that newer ones must not push aside, such as a fault or a stop.</summary>
    void SayUrgent(string text, string voice, int volume) => Say(text, voice, volume);

    /// <summary>Stops what is being said and drops what waits to be. A speech that cannot be stopped does nothing.</summary>
    void Silence()
    {
    }
}
