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
using Net.Codecrete.QrCodeGenerator;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A QR code as a picture, drawn on this computer: nothing is sent to anyone to make it.</summary>
public static class QrSvg
{
    /// <summary>The code for some text as SVG, dark on light with a border so that a phone's camera can find it.</summary>
    public static string Of(string text)
    {
        var document = QrCode.EncodeText(text, QrCode.Ecc.Medium).ToSvgString(4, "#ffffff", "#000000");
        // The picture alone, to sit in a page: not the XML declaration and the document type before it.
        return document[document.IndexOf("<svg", StringComparison.Ordinal)..];
    }
}
