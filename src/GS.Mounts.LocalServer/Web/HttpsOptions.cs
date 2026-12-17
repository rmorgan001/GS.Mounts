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
using System.Security.Cryptography.X509Certificates;

namespace GS.Mounts.LocalServer.Web;

/// <summary>The secure pages: the port they are served on, the certificate for each connection, and what a phone is given to trust it.</summary>
/// <param name="Port">The HTTPS port.</param>
/// <param name="Certificate">The certificate to use now.</param>
/// <param name="Authority">The local authority's certificate (DER), or null when the user's own certificate is used.</param>
public sealed record HttpsOptions(int Port, Func<X509Certificate2> Certificate, byte[]? Authority);
