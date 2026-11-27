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
namespace GS.Mounts.LocalServer.Com;

/// <summary>GUIDs owned by GreenSwampMounts, recorded once (spec section 1). Never reuse GSServer's.</summary>
internal static class ComIds
{
    public const string AppId = "{8563C1E8-7F90-4076-931D-FA00488FC601}";
    public const string Telescope1 = "C091D979-3E1F-4C66-B5BD-5DA5D97A490D";
    public const string Telescope2 = "9F2AB467-F1EE-4EDE-AC2A-3B44D78E6F56";
    public const string Telescope3 = "969420F9-F2BE-4298-BB8E-DDBF9B04CBBF";
    public const string Telescope4 = "5DE5B506-D708-4E65-B068-B25E0A3F9C81";
    public const string Telescope5 = "1C22DC3B-B660-4D7F-931D-7E0AACE972F4";
    public const string Telescope6 = "D4029B67-8517-40D9-A860-54A35E526880";

    public const string ActionListInterface = "9304440F-CA3B-4357-818D-C4C8C36171C6";
    public const string ActionList = "704A2FA5-38C8-465B-ABD2-8A80B5FBB173";
    public const string AxisRates = "609D6F49-DCDD-4BD6-BB14-975FC43A0EDE";
    public const string Rate = "F88C0D87-BD17-4F3C-9DC2-BDBFFA517C8F";
    public const string TrackingRates = "096BC807-C8D4-4029-AEED-A10193C55C49";
}
