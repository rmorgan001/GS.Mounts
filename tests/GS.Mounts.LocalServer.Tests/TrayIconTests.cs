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
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The notification area shows the Green Swamp icon.</summary>
public sealed class TrayIconTests
{
    [Fact]
    public void The_icon_is_Green_Swamp_s_and_not_Windows_blank_one()
    {
        using var icon = TrayIcon.Picture(new System.Drawing.Size(128, 128));
        using var drawn = icon.ToBitmap();
        using var blank = new System.Drawing.Icon(System.Drawing.SystemIcons.Application, 128, 128).ToBitmap();

        (drawn.Width, drawn.Height).ShouldBe((128, 128));
        Pixels(drawn).ShouldNotBe(Pixels(blank));
    }

    private static int[] Pixels(System.Drawing.Bitmap picture) =>
    [
        .. Enumerable.Range(0, picture.Height).SelectMany(y =>
            Enumerable.Range(0, picture.Width).Select(x => picture.GetPixel(x, y).ToArgb()))
    ];
}
