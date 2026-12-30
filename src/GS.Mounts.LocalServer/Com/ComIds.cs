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

    public const string MountApi1 = "4ADB37E9-260F-42DD-A9A9-E690B1E7E757";
    public const string MountApi2 = "DD892DED-398C-4EBA-BA0F-55AF354CE370";
    public const string MountApi3 = "B9F09C7B-71F5-4BEC-AC11-B45EC41164C6";
    public const string MountApi4 = "B054E4B2-4CC4-4CFA-BBA0-328FC3A9BF11";
    public const string MountApi5 = "D8011139-F5C5-4245-A31B-2E4705CD12F4";
    public const string MountApi6 = "42AB5411-BF5A-46B6-967F-2112D162988B";

    public const string ApiCapabilities = "7973F01E-A1B0-441A-B0B4-0A77C076D1D9";
    public const string ApiSnapshot = "AB1E4B33-8820-4B22-88D0-1C445B6017F3";
    public const string ApiPositions = "AA2C2632-1AD7-48D6-8C21-77BE53FCF74C";
    public const string ApiGotoSide = "C11E13E9-7D70-4A0A-BFAD-DDFACDA9DAA5";
    public const string ApiLinkStatistics = "8478E189-1FE5-4ABD-8FA8-2E2CE3B81056";
    public const string ApiLaneStatistics = "88B3DDAC-1246-4F6C-9672-92AAE8CB10DB";

    public const string ActionListInterface = "9304440F-CA3B-4357-818D-C4C8C36171C6";
    public const string ActionList = "704A2FA5-38C8-465B-ABD2-8A80B5FBB173";
    public const string AxisRates = "609D6F49-DCDD-4BD6-BB14-975FC43A0EDE";
    public const string Rate = "F88C0D87-BD17-4F3C-9DC2-BDBFFA517C8F";
    public const string TrackingRates = "096BC807-C8D4-4029-AEED-A10193C55C49";
}
