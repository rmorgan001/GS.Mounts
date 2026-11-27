' Operates slot 1 (a simulated mount) the way a script does: late bound, through IDispatch.
Option Explicit
Dim t, item, count, state, ra, dec

Sub Expect(what, ok)
    If ok Then WScript.Echo "pass  " & what Else WScript.Echo "FAIL  " & what
End Sub

Sub ExpectError(what, number)
    Expect what & " raises " & Hex(number), Err.Number = number
    If Err.Number <> number Then WScript.Echo "      got " & Hex(Err.Number) & " " & Err.Description
    Err.Clear
End Sub

Sub Wait()
    Dim n
    For n = 1 To 600
        If Not t.Slewing Then Exit Sub
        WScript.Sleep 100
    Next
    WScript.Echo "FAIL  still slewing"
End Sub

Set t = CreateObject("ASCOM.GS.Mounts.Telescope1")
Expect "InterfaceVersion", t.InterfaceVersion = 4
Expect "SupportedActions is empty", t.SupportedActions.Count = 0

On Error Resume Next
ra = t.RightAscension
ExpectError "reading before connecting", &H80040407
On Error GoTo 0

t.Connected = True
Expect "Connected", t.Connected
Expect "AtHome", t.AtHome
Expect "CanSlewAsync", t.CanSlewAsync

count = 0
For Each item In t.AxisRates(0)
    count = count + 1
    Expect "axis rate maximum", item.Maximum = 4
Next
Expect "AxisRates enumerates", count = 1 And t.AxisRates(0).Count = 1 And t.AxisRates(0)(1).Maximum = 4

count = 0
For Each item In t.TrackingRates
    count = count + 1
Next
Expect "TrackingRates enumerates", count = 4 And t.TrackingRates.Count = 4 And t.TrackingRates.Item(1) = 0

count = 0
For Each state In t.DeviceState
    count = count + 1
    If state.Name = "AtHome" Then Expect "DeviceState AtHome", state.Value = True
Next
Expect "DeviceState enumerates", count = 13

t.Tracking = True
ra = t.SiderealTime - 6
If ra < 0 Then ra = ra + 24
t.SlewToCoordinatesAsync ra, 86
Wait
Expect "slewed", Abs(t.Declination - 86) < 0.01 And t.Tracking

On Error Resume Next
t.SlewToCoordinatesAsync 25, 0
ExpectError "an impossible right ascension", &H80040401
dec = t.ApertureArea
ExpectError "ApertureArea", &H80040400
t.CommandBlind "x", False
ExpectError "CommandBlind", &H80040400
On Error GoTo 0

t.Park
Wait
Expect "parked", t.AtPark
On Error Resume Next
t.MoveAxis 0, 1
ExpectError "moving while parked", &H80040408
On Error GoTo 0
t.Unpark
Expect "unparked", Not t.AtPark

t.Connected = False
Expect "disconnected", Not t.Connected
