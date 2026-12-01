' Mount API sample for a simulated mount: cscript //nologo MountApi.vbs [slot]
' The slot defaults to 1. It moves the declination axis a little and puts it back.
' The slot's Control setting must be "Shared" or "API only": a new slot is "ASCOM only", which lets a script
' read the mount but not move it. Change it on the mount's setup page.
Option Explicit
Dim slot, api, state, positions, start, simulator, n

slot = 1
If WScript.Arguments.Count > 0 Then slot = CInt(WScript.Arguments(0))

Set api = CreateObject("GS.Mount" & slot & ".MountApi")
WScript.Echo "Slot " & api.Slot & ": " & api.DriverId & ", " & api.ControlMode
If api.ControlMode = "AscomOnly" Then
    WScript.Echo "Set Control to Shared or API only on the setup page of mount " & slot & ", then run this again."
    WScript.Quit 1
End If
api.Connect

Set state = api.GetSnapshot()
WScript.Echo "Alignment mode " & api.Capabilities.AlignmentMode & ", can park " & api.Capabilities.CanPark
WScript.Echo "RA " & FormatNumber(state.RightAscension, 4) & " h, Dec " & FormatNumber(state.Declination, 3)
WScript.Echo "Axis 1 " & FormatNumber(api.GetAxisPosition(1), 3) & " deg, " & api.GetAxisSteps(1) & " steps"

start = api.GetAxisPosition(2)
api.AxisGoTo 2, start - 1
For n = 1 To 200
    If Not api.GetSnapshot().Slewing Then Exit For
    WScript.Sleep 100
Next
Set positions = api.GetPositionsAndTime()
WScript.Echo "Axis 2 moved to " & FormatNumber(positions.Axis2Degrees, 3) & " at " & positions.SampleUtc & " UTC"

api.AxisSlew 2, 1
WScript.Sleep 500
api.AxisStop 2
api.AxisGoTo 2, start
For n = 1 To 200
    If Not api.GetSnapshot().Slewing Then Exit For
    WScript.Sleep 100
Next
WScript.Echo "Axis 2 back at " & FormatNumber(api.GetAxisPosition(2), 3)

Set simulator = api.Extension
simulator.LatencyMilliseconds = 5
WScript.Echo "Simulator latency " & simulator.LatencyMilliseconds & " ms"
WScript.Echo "Round trip " & FormatNumber(api.GetLinkStatistics().Normal.AverageRoundTripMs, 1) & " ms"
WScript.Echo "Fault: " & api.GetLastFault()

api.Disconnect
WScript.Echo "done"
