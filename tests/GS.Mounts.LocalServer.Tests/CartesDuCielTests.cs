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
using System.Net;
using System.Net.Sockets;
using System.Text;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Cdc;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>GSServer's Cartes du Ciel dialog: read the observatory from the program, or send it the site.</summary>
public sealed class CartesDuCielTests
{
    [Fact]
    public void The_site_is_sent_as_GSServer_sends_it()
    {
        CartesDuCielProtocol.SetCommand(51.5, -0.125, 30)
            .ShouldBe("SETOBS LAT:+51d30m00.000sLON:+0d07m30.000sALT:30mOBS:GS Mounts");
        // West of Greenwich is plus in Cartes du Ciel, so east is minus.
        CartesDuCielProtocol.SetCommand(-33.9, 151.2, 58.5)
            .ShouldBe("SETOBS LAT:-33d54m00.000sLON:-151d12m00.000sALT:58.5mOBS:GS Mounts");
    }

    [Fact]
    public void The_observatory_is_read_from_its_reply()
    {
        var (latitude, longitude, elevation) =
            CartesDuCielProtocol.ParseObs("LAT:+51d30m00.000sLON:+0d07m30.000s ALT:30mOBS:Home");

        (latitude, longitude, elevation).ShouldBe((51.5, -0.125, 30));
    }

    [Theory]
    [InlineData("LAT:-33d54m00sLON:-151d12m00s ALT:58.5MOBS:x", -33.9, 151.2, 58.5)]
    [InlineData("LAT:+29d34m14.6sLON:+98d16m12.6s ALT:227mOBS:x", 29.570722, -98.270167, 227)]
    public void Other_replies_are_read_too(string reply, double latitude, double longitude, double elevation)
    {
        var read = CartesDuCielProtocol.ParseObs(reply);

        read.Latitude.ShouldBe(latitude, 0.00001);
        read.Longitude.ShouldBe(longitude, 0.00001);
        read.Elevation.ShouldBe(elevation, 0.001);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ERROR")]
    [InlineData("LAT:+51d30m00.000sLON:+0d07m30.000s")]
    public void A_reply_without_a_place_is_refused(string reply)
    {
        Should.Throw<InvalidDataException>(() => CartesDuCielProtocol.ParseObs(reply));
    }

    [Fact]
    public void What_is_sent_comes_back_the_same()
    {
        var (latitude, longitude, elevation) =
            CartesDuCielProtocol.ParseObs(CartesDuCielProtocol.SetCommand(-33.8688, 151.2093, 12).Replace("SETOBS ", ""));

        latitude.ShouldBe(-33.8688, 0.000001);
        longitude.ShouldBe(151.2093, 0.000001);
        elevation.ShouldBe(12.0, 0.000001);
    }

    // A stand-in for Cartes du Ciel: one connection at a time, one command, one reply.
    private sealed class Program : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Task _serving;

        public Program(string reply)
        {
            _listener.Start();
            _serving = Task.Run(async () =>
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    var stream = client.GetStream();
                    var buffer = new byte[200];
                    var read = await stream.ReadAsync(buffer);
                    Heard.Add(Encoding.ASCII.GetString(buffer, 0, read).TrimEnd());
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(reply));
                }
            });
        }

        public List<string> Heard { get; } = [];

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public void Dispose() => _listener.Stop();
    }

    [Fact]
    public async Task The_program_is_asked_over_the_network()
    {
        using var cdc = new Program("LAT:+51d30m00.000sLON:+0d07m30.000s ALT:30mOBS:Home");

        var place = await new TcpCartesDuCiel().GetObsAsync("127.0.0.1", cdc.Port, CancellationToken.None);

        cdc.Heard.ShouldBe(["GETOBS"]);
        place.ShouldBe((51.5, -0.125, 30));
    }

    [Fact]
    public async Task The_site_is_told_to_the_program()
    {
        using var cdc = new Program("OK");

        await new TcpCartesDuCiel().SetObsAsync("127.0.0.1", cdc.Port, 51.5, -0.125, 30, CancellationToken.None);

        cdc.Heard.ShouldBe(["SETOBS LAT:+51d30m00.000sLON:+0d07m30.000sALT:30mOBS:GS Mounts"]);
    }

    [Fact]
    public async Task A_program_that_refuses_the_site_says_so()
    {
        using var cdc = new Program("Failed! Bad position");

        var told = () => new TcpCartesDuCiel().SetObsAsync("127.0.0.1", cdc.Port, 51.5, -0.125, 30, CancellationToken.None);

        (await Should.ThrowAsync<InvalidDataException>(told)).Message.ShouldContain("Failed");
    }

    [Fact]
    public async Task A_program_not_running_says_so()
    {
        int free;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            free = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        var refused = await Should.ThrowAsync<IOException>(() =>
            new TcpCartesDuCiel().GetObsAsync("127.0.0.1", free, CancellationToken.None));

        refused.Message.ShouldContain("Cartes du Ciel");
    }

    [Fact]
    public async Task An_address_that_is_not_one_is_refused()
    {
        await Should.ThrowAsync<ArgumentException>(() =>
            new TcpCartesDuCiel().GetObsAsync("not an address", 3292, CancellationToken.None));
    }

    // ---- The settings and the dialog -----------------------------------------------------------------------

    private sealed class Fake : ICartesDuCiel
    {
        public (double, double, double) Place { get; set; } = (51.5, -0.125, 30);
        public List<string> Calls { get; } = [];
        public Exception? Fails { get; set; }

        public Task<(double Latitude, double Longitude, double Elevation)> GetObsAsync(
            string address, int port, CancellationToken cancellationToken)
        {
            Calls.Add($"get {address}:{port}");
            return Fails is null ? Task.FromResult(Place) : Task.FromException<(double, double, double)>(Fails);
        }

        public Task SetObsAsync(string address, int port, double latitude, double longitude, double elevation,
            CancellationToken cancellationToken)
        {
            Calls.Add($"set {address}:{port} {latitude} {longitude} {elevation}");
            return Fails is null ? Task.CompletedTask : Task.FromException(Fails);
        }
    }

    [Fact]
    public void The_usual_address_and_port_are_GSServer_s()
    {
        var server = new ServerSettings();

        (server.CdcAddress, server.CdcPort).ShouldBe(("127.0.0.1", 3292));
        SettingsValidator.Check(new ServerSettings { CdcPort = 0 }).Any(p => p.Path == "cdcPort").ShouldBeTrue();
        SettingsValidator.Check(new ServerSettings { CdcAddress = "nowhere" }).Any(p => p.Path == "cdcAddress").ShouldBeTrue();
        SettingsValidator.Check(new ServerSettings { CdcAddress = "192.168.1.20" }).Any(p => p.Path == "cdcAddress").ShouldBeFalse();
    }

    [Fact]
    public async Task Getting_fills_in_the_place_and_remembers_the_address()
    {
        var fake = new Fake();
        (string, int)? kept = null;
        var view = new CdcViewModel(fake) { Address = "192.168.1.20", Port = "3300", Remember = (a, p) => kept = (a, p) };

        await view.GetAsync();

        view.ErrorMessage.ShouldBeNull();
        view.Place.ShouldBe((51.5, -0.125, 30));
        fake.Calls.ShouldBe(["get 192.168.1.20:3300"]);
        kept.ShouldBe(("192.168.1.20", 3300));
    }

    [Fact]
    public async Task Sending_gives_the_site_and_says_what_to_do_next()
    {
        var fake = new Fake();
        var view = new CdcViewModel(fake);

        await view.SendAsync(51.5, -0.125, 30);

        view.ErrorMessage.ShouldBeNull();
        view.Sent.ShouldBeTrue();
        fake.Calls.ShouldBe(["set 127.0.0.1:3292 51.5 -0.125 30"]);
    }

    [Fact]
    public async Task A_failure_is_shown_and_nothing_is_filled_in()
    {
        var view = new CdcViewModel(new Fake { Fails = new IOException("Cartes du Ciel did not answer") });

        await view.GetAsync();

        view.ErrorMessage.ShouldBe("Cartes du Ciel did not answer");
        view.Place.ShouldBeNull();
    }

    [Fact]
    public async Task A_port_that_is_not_a_number_is_refused_before_asking()
    {
        var fake = new Fake();
        var view = new CdcViewModel(fake) { Port = "abc" };

        await view.GetAsync();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("port");
        fake.Calls.ShouldBeEmpty();
    }
}