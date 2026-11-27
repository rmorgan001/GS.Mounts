' COM spike: late-bound (IDispatch) client. Run with 64-bit and 32-bit cscript.
Option Explicit
Dim t
On Error Resume Next
Set t = CreateObject("ASCOM.GS.Mounts.Telescope1")
Check "create"
t.Connected = True
Check "set Connected"
WScript.Echo "Name=" & t.Name
Check "get Name"
WScript.Echo "RightAscension=" & t.RightAscension
Check "get RightAscension"
WScript.Echo "ServerInfo=" & t.Action("ServerInfo", "")
Check "Action"
Dim item, list
WScript.Echo "AxisRates=" & t.AxisRates(0).Count
Check "AxisRates"
WScript.Echo "TrackingRates=" & t.TrackingRates.Count
Check "TrackingRates.Count"
WScript.Echo "TrackingRates(1)=" & t.TrackingRates.Item(1)
Check "TrackingRates.Item"
list = ""
For Each item In t.TrackingRates
  list = list & item & ";"
Next
Check "TrackingRates enumeration"
WScript.Echo "TrackingRates=" & list
WScript.Echo "DeviceState.Count=" & t.DeviceState.Count
Check "DeviceState.Count"
list = ""
For Each item In t.DeviceState
  list = list & item.Name & "=" & item.Value & ";"
Next
Check "DeviceState enumeration"
WScript.Echo "DeviceState=" & list
' Relies on DispatchArrayList (see docs/PROGRESS.md, problem 1).
WScript.Echo "SupportedActions.Count=" & t.SupportedActions.Count
Check "SupportedActions.Count"
list = ""
For Each item In t.SupportedActions
  list = list & item & ";"
Next
Check "SupportedActions enumeration"
WScript.Echo "SupportedActions=" & list
t.Connected = False
Check "clear Connected"
Set t = Nothing
WScript.Echo "PASS"

Sub Check(stage)
  If Err.Number <> 0 Then
    WScript.Echo "FAIL at " & stage & ": 0x" & Hex(Err.Number) & " " & Err.Description
    WScript.Quit 1
  End If
End Sub
