/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
namespace GS.Mounts.Core.Domain;

/// <summary>Which directions guide pulses have just arrived from, whether or not the mount took them.</summary>
/// <param name="North">From the north.</param>
/// <param name="South">From the south.</param>
/// <param name="East">From the east.</param>
/// <param name="West">From the west.</param>
/// <param name="Refused">One of them came with tracking off, and was not run.</param>
public sealed record GuideActivity(bool North, bool South, bool East, bool West, bool Refused);
