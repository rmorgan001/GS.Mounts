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
namespace GS.Mounts.Drivers.Simulator;

/// <summary>
/// One simulated axis. Rates are constant between commands and a slew follows a trapezoidal speed profile,
/// so the position at any time follows from the elapsed time alone. The position counter can be redefined;
/// the true angle of the axis, which the home sensor sees, cannot.
/// </summary>
/// <param name="sensor">True angle of the home sensor.</param>
/// <param name="powerOn">True angle of the axis when the counter reads zero.</param>
internal sealed class VirtualAxis(double sensor, double powerOn)
{
    /// <summary>A planned move: accelerate from <c>Speed</c>, hold the peak, brake to rest.</summary>
    private sealed record Move(double Start, double Direction, double Speed, double Peak, double Acceleration,
        double AccelerateTime, double CruiseTime, double BrakeTime)
    {
        public double Duration => AccelerateTime + CruiseTime + BrakeTime;

        public (double Position, double Speed) At(double t)
        {
            t = Math.Min(t, Duration);
            var t1 = Math.Min(t, AccelerateTime);
            var distance = Speed * t1 + Acceleration * t1 * t1 / 2;
            var speed = Speed + Acceleration * t1;
            var t2 = Math.Clamp(t - AccelerateTime, 0, CruiseTime);
            distance += Peak * t2;
            var t3 = Math.Clamp(t - AccelerateTime - CruiseTime, 0, BrakeTime);
            distance += Peak * t3 - Acceleration * t3 * t3 / 2;
            if (t3 > 0) speed = Peak - Acceleration * t3;
            return (Start + Direction * distance, t >= Duration ? 0 : speed);
        }

        public static Move To(double from, double to, double maximum, double acceleration)
        {
            var distance = Math.Abs(to - from);
            var peak = Math.Min(maximum, Math.Sqrt(distance * acceleration));
            var ramp = peak / acceleration;
            var cruise = peak > 0 ? Math.Max(0, (distance - peak * ramp) / peak) : 0;
            return new Move(from, Math.Sign(to - from), 0, peak, acceleration, ramp, cruise, ramp);
        }

        public static Move Brake(double from, double direction, double speed, double acceleration) =>
            new(from, direction, speed, speed, acceleration, 0, 0, speed / acceleration);
    }

    private double _position;
    // True angle less the counter.
    private double _offset = powerOn;
    private double? _trip;
    private Move? _move;
    private double _moveElapsed;
    private bool _forward = true;

    public double Tracking { get; set; }
    public double Pulse { get; set; }
    public double MoveRate { get; set; }
    public double SlewRate { get; set; }
    public double OffsetRate { get; set; }

    public double Position => _position;

    /// <summary>The axis's true angle, which no counter write changes.</summary>
    public double TrueAngle => _position + _offset;

    /// <summary>Moves the axis by hand with the clutch released: its true angle changes and the counter does not.</summary>
    public void Slip(double degrees) => _offset += degrees;

    /// <summary>Loses power: everything stops, the counter reads zero where the axis is, and the sensor is forgotten.</summary>
    public void PowerLoss()
    {
        Stop(instant: true, acceleration: 1);
        Redefine(0);
        _trip = null;
    }
    public bool Slewing => _move is not null || MoveRate != 0 || SlewRate != 0;
    public bool Stopped => _move is null && Rate == 0;
    public bool Forward => _forward;

    /// <summary>The counter where the sensor was last passed, or null since the last reset.</summary>
    public double? Trip => _trip;

    /// <summary>The sensor lies in the positive direction.</summary>
    public bool SensorAhead => _position + _offset <= sensor;

    public void ResetSensor() => _trip = null;

    // Move-axis replaces tracking and its offset, as in the GSServer simulator.
    private double Rate => (MoveRate != 0 ? MoveRate : Tracking + OffsetRate) + SlewRate + Pulse;

    public void Advance(double seconds)
    {
        if (_move is not null)
        {
            var used = Math.Min(seconds, _move.Duration - _moveElapsed);
            _moveElapsed += used;
            SetPosition(_move.At(_moveElapsed).Position);
            if (_moveElapsed < _move.Duration - 1e-12) return;
            _move = null;
            seconds -= used;
        }
        SetPosition(_position + Rate * seconds);
    }

    public void GoTo(double target, double maximum, double acceleration)
    {
        _moveElapsed = 0;
        _move = target == _position ? null : Move.To(_position, target, maximum, acceleration);
        if (_move is not null) _forward = _move.Direction > 0;
    }

    public void Stop(bool instant, double acceleration)
    {
        Tracking = Pulse = MoveRate = SlewRate = OffsetRate = 0;
        if (_move is null) return;
        var (_, speed) = _move.At(_moveElapsed);
        _move = instant || speed <= 0 ? null : Move.Brake(_position, _move.Direction, speed, acceleration);
        _moveElapsed = 0;
    }

    public void Redefine(double position)
    {
        _offset += _position - position;
        _position = position;
        _move = null;
    }

    private void SetPosition(double position)
    {
        if (position != _position) _forward = position > _position;
        if (_position + _offset < sensor != position + _offset < sensor) _trip = sensor - _offset;
        _position = position;
    }
}
