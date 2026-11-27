// .NET Framework 4.8 clients: early-bound to the Platform interface, and ASCOM.DriverAccess.
using System;
using System.Collections;
using ASCOM.DeviceInterface;

internal static class Client
{
    private static int _failed;

    private static void Check(string name, Func<string> body)
    {
        try { Console.WriteLine("  ok   " + name + ": " + body()); }
        catch (Exception e) { _failed++; Console.WriteLine("  FAIL " + name + ": " + e.GetType().Name + ": " + e.Message); }
    }

    private static string Join(IEnumerable items)
    {
        var text = "";
        foreach (var item in items) text += item + ";";
        return text;
    }

    // ITrackingRates has GetEnumerator but does not derive from IEnumerable.
    private static string Rates(ITrackingRates rates)
    {
        var text = "";
        foreach (var rate in rates) text += rate + ";";
        return text;
    }

    private static string Actions(IEnumerable items)
    {
        var text = Join(items);
        if (!text.Contains("ServerInfo")) throw new InvalidOperationException("got '" + text + "'");
        return text;
    }

    private static int Main(string[] args)
    {
        if (args[1] == "early")
        {
            var t = (ITelescopeV4)Activator.CreateInstance(Type.GetTypeFromProgID(args[0], true));
            Check("Connected", () => { t.Connected = true; return t.Connected.ToString(); });
            Check("Name", () => t.Name);
            Check("RightAscension", () => t.RightAscension.ToString());
            Check("AxisRates", () => t.AxisRates(TelescopeAxes.axisPrimary).Count.ToString());
            Check("TrackingRates", () => Rates(t.TrackingRates));
            Check("DeviceState", () => t.DeviceState.Count.ToString());
            Check("SupportedActions", () => { ArrayList list = t.SupportedActions; return Actions(list); });
            Check("Action", () => t.Action("ServerInfo", ""));
            t.Connected = false;
        }
        else
        {
            using (var t = new ASCOM.DriverAccess.Telescope(args[0]))
            {
                Check("Connected", () => { t.Connected = true; return t.Connected.ToString(); });
                Check("Name", () => t.Name);
                Check("RightAscension", () => t.RightAscension.ToString());
                Check("AxisRates", () => t.AxisRates(TelescopeAxes.axisPrimary).Count.ToString());
                Check("TrackingRates", () => Rates(t.TrackingRates));
                Check("DeviceState", () => t.DeviceState.Count.ToString());
                Check("SupportedActions", () => Actions(t.SupportedActions));
                Check("Action", () => t.Action("ServerInfo", ""));
                t.Connected = false;
            }
        }
        return _failed;
    }
}
