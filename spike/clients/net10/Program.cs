// .NET 10 client using ASCOM Library DriverAccess, as NINA does.
using ASCOM.Com.DriverAccess;

var failed = 0;
using var t = new Telescope(args[0]);
void Check(string name, Func<string> body)
{
    try { Console.WriteLine($"  ok   {name}: {body()}"); }
    catch (Exception e) { failed++; Console.WriteLine($"  FAIL {name}: {e.GetType().Name}: {e.Message}"); }
}
Check("Connected", () => { t.Connected = true; return t.Connected.ToString(); });
Check("Name", () => t.Name);
Check("RightAscension", () => t.RightAscension.ToString());
Check("AxisRates", () => t.AxisRates(ASCOM.Common.DeviceInterfaces.TelescopeAxis.Primary).Count.ToString());
Check("TrackingRates", () =>
{
    var text = "";
    foreach (var rate in t.TrackingRates) text += rate + ";";
    return text;
});
Check("DeviceState", () => string.Join(";", t.DeviceState.Select(s => s.Name)));
Check("SupportedActions", () =>
{
    var list = string.Join(";", t.SupportedActions);
    return list.Contains("ServerInfo") ? list : throw new InvalidOperationException($"got '{list}'");
});
Check("Action", () => t.Action("ServerInfo", ""));
Check("not-implemented exception", () =>
{
    try { _ = t.ApertureArea; } catch (Exception e) when (e.GetType().Name.Contains("NotImplemented")) { return e.GetType().Name; }
    throw new InvalidOperationException("no NotImplemented exception");
});
t.Connected = false;
return failed;
