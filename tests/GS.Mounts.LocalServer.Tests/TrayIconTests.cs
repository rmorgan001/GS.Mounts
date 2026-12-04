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

    [Fact]
    public void The_menu_s_heading_names_the_program_on_a_colour_of_its_own_across_its_width() => OnStaThread(() =>
    {
        using var strip = new System.Windows.Forms.ContextMenuStrip();
        var heading = TrayIcon.Heading();
        strip.Items.AddRange([heading, new System.Windows.Forms.ToolStripMenuItem("A much longer entry beneath it")]);
        strip.CreateControl();
        strip.Size = strip.GetPreferredSize(System.Drawing.Size.Empty);
        strip.PerformLayout();
        using var drawn = new System.Drawing.Bitmap(strip.Width, strip.Height);
        strip.DrawToBitmap(drawn, new System.Drawing.Rectangle(System.Drawing.Point.Empty, strip.Size));

        heading.Text.ShouldBe("GreenSwamp Mounts");
        // A heading, not an entry: nothing happens to it.
        heading.CanSelect.ShouldBeFalse();
        heading.BackColor.ShouldNotBe(strip.BackColor);
        foreach (var x in new[] { heading.Bounds.Left + 2, heading.Bounds.Right - 3 })
            drawn.GetPixel(x, heading.Bounds.Top + 1).ToArgb().ShouldBe(heading.BackColor.ToArgb());
    });

    // Windows' menus belong to a thread of this kind.
    private static void OnStaThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    private static int[] Pixels(System.Drawing.Bitmap picture) =>
    [
        .. Enumerable.Range(0, picture.Height).SelectMany(y =>
            Enumerable.Range(0, picture.Width).Select(x => picture.GetPixel(x, y).ToArgb()))
    ];
}
