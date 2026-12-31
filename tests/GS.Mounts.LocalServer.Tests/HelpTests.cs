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
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Help;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The user guide, opened from the far right of the header.</summary>
public sealed class HelpTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Fact]
    public async Task Help_is_the_last_thing_in_the_header_and_opens_its_own_window()
    {
        var header = Regex.Match(await Page("/"), "<header.*?</header>", RegexOptions.Singleline).Value;

        var link = Regex.Match(header, "<a [^>]*class=\"help-button\"[^>]*>.*?</a>", RegexOptions.Singleline);
        link.Success.ShouldBeTrue();
        link.Value.ShouldContain("href=\"help\"");
        link.Value.ShouldContain("target=\"gs-mounts-help\"");
        link.Value.ShouldContain("aria-label=\"Help\"");
        var stop = header.IndexOf(">STOP ALL MOUNTS</button>", StringComparison.Ordinal);
        stop.ShouldBeGreaterThan(0);
        header.IndexOf(link.Value, StringComparison.Ordinal).ShouldBeGreaterThan(stop);
    }

    [Fact]
    public async Task The_guide_stands_alone_with_contents_that_lead_to_their_sections()
    {
        var page = await Page("/help");

        page.ShouldNotContain("<nav class=\"menu\"");
        // The guide's words name the button, so it is the button itself that must not be there.
        Regex.IsMatch(page, "<button[^>]*>\\s*STOP ALL MOUNTS\\s*</button>").ShouldBeFalse();
        var links = Regex.Matches(page, "href=\"help#([\\w-]+)\"").Select(m => m.Groups[1].Value).ToList();
        var sections = Regex.Matches(page, "<section id=\"([\\w-]+)\"").Select(m => m.Groups[1].Value).ToList();
        links.Count.ShouldBeGreaterThan(8);
        // In-page links go through "help#": a bare fragment would resolve against the site's root.
        links.Distinct().ShouldBe(sections);
        page.ShouldNotContain("href=\"#");
    }

    private async Task<string> Guide(string language)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            language: () => language);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/help"));
    }

    private static List<string> Found(string page, string pattern) =>
        [.. Regex.Matches(page, pattern).Select(m => m.Groups[1].Value)];

    // Each language has the whole guide: the same sections, entries and list items as the English.
    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("it-IT")]
    [InlineData("zh-CN")]
    public async Task The_guide_is_whole_in_every_language(string language)
    {
        var english = await Guide("en-US");

        var page = await Guide(language);

        page.ShouldContain($"<article class=\"help-text\" lang=\"{language}\"");
        page.ShouldNotContain("Getting started");
        Found(page, "<section id=\"([\\w-]+)\"").ShouldBe(Found(english, "<section id=\"([\\w-]+)\""));
        Found(page, "href=\"help#([\\w-]+)\"").ShouldBe(Found(english, "href=\"help#([\\w-]+)\""));
        foreach (var tag in new[] { "<dt>", "<li", "<p", "<code>" })
            Regex.Matches(page, tag).Count.ShouldBe(Regex.Matches(english, tag).Count, tag);
        // Names that no language changes.
        foreach (var name in new[]
                 {
                     "ASCOM.GS.Mount1.Telescope", "GS.Mount6.MountApi", "GS Mount 1", "5050", "settings.json",
                     "sites.json", "/register"
                 })
            page.ShouldContain(name);
    }

    // How a phone is let in, in the order it must be done: the codes are not shown until the server has been
    // restarted with network access on, and until 0.1.13 the guide said nothing of the restart, the PIN, the switch
    // on each mount or the codes. The names are those on the pages in that language.
    [Theory]
    [InlineData("en-US", "Network access", "PIN for the hand control", "Restart the server", "Phone access",
        "Trust this server")]
    [InlineData("de-DE", "Netzwerkzugriff", "PIN für die Handsteuerung", "Starten Sie den Server neu",
        "Zugriff per Telefon", "Diesem Server vertrauen")]
    [InlineData("fr-FR", "Accès réseau", "PIN de la raquette", "Redémarrez le serveur", "Accès par téléphone",
        "Faire confiance à ce serveur")]
    [InlineData("it-IT", "Accesso dalla rete", "PIN della pulsantiera", "Riavvia il server", "Accesso da telefono",
        "Fidati di questo server")]
    [InlineData("zh-CN", "网络访问", "手控 PIN", "重启服务器", "手机访问", "信任此服务器")]
    public async Task The_guide_says_how_a_phone_is_let_in_with_the_restart_before_the_code(
        string language, string network, string pin, string restart, string access, string trust)
    {
        var page = await Guide(language);

        var from = page.IndexOf("<section id=\"phones\">", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(0, "the guide has no section on phones and tablets");
        var section = page[from..page.IndexOf("</section>", from, StringComparison.Ordinal)];
        var at = new[] { network, pin, restart, access, trust }
            .Select(name => section.IndexOf(name, StringComparison.Ordinal)).ToArray();
        at.ShouldAllBe(index => index >= 0);
        at.ShouldBe(at.Order());
        section.ShouldContain("30");
        section.ShouldContain(".local");
        // It stands before the alerts sent to a phone, which is another thing.
        from.ShouldBeLessThan(page.IndexOf("<section id=\"phone\">", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("it-IT")]
    [InlineData("zh-CN")]
    public async Task The_guide_says_where_the_support_skill_is(string language)
    {
        var page = await Guide(language);

        Section(page, "skill").ShouldContain($"<code>{HtmlEncoder.Default.Encode(SupportSkill.Zip)}</code>");
    }

    private static string Section(string page, string id)
    {
        var section = Regex.Match(page, $"<section id=\"{id}\">.*?</section>", RegexOptions.Singleline);
        section.Success.ShouldBeTrue($"the guide has no section {id}");
        // A sentence may run over two lines of the file.
        return Regex.Replace(section.Value, "\\s+", " ");
    }

    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        return root;
    }

    private static string Source(params string[] path) => File.ReadAllText(Path.Combine([Root(), "src", .. path]));

    private static Dictionary<string, string> Words(string language)
    {
        var file = language == "en-US" ? "Strings.resx" : $"Strings.{language}.resx";
        return XDocument.Parse(Source("GS.Mounts.Localization", file)).Root!.Elements("data")
            .ToDictionary(entry => entry.Attribute("name")!.Value, entry => entry.Element("value")!.Value);
    }

    // The menu shows what is ticked on the Menu Items card, so a page the guide sends the reader to may not be in it.
    [Theory]
    [InlineData("en-US", "Menu Items", "Overview")]
    [InlineData("de-DE", "Menüeinträge", "Übersicht")]
    [InlineData("fr-FR", "Éléments du menu", "Vue d’ensemble")]
    [InlineData("it-IT", "Voci del menu", "Panoramica")]
    [InlineData("zh-CN", "菜单项", "概览")]
    public async Task The_guide_says_how_to_choose_what_the_menu_shows(
        string language, string menuItems, string overview)
    {
        var page = await Guide(language);

        Section(page, "settings").ShouldContain($"<li><strong>{menuItems}</strong>");
        Section(page, "wizard").ShouldContain(overview);
        Section(page, "wizard").ShouldContain(menuItems);
        // A mount not in the menu is opened from the Overview page.
        Section(page, "start").ShouldContain(overview);
        Section(page, "notices").ShouldContain(menuItems);
    }

    [Theory]
    [InlineData("en-US", "the six telescope profiles")]
    [InlineData("de-DE", "die sechs Teleskopprofile")]
    [InlineData("fr-FR", "les six profils de télescope")]
    [InlineData("it-IT", "i sei profili di telescopio")]
    [InlineData("zh-CN", "六个望远镜配置文件")]
    public async Task The_guide_names_the_menus_entries_and_the_cards_boxes_as_the_pages_do(
        string language, string sixProfiles)
    {
        var words = Words(language);
        var page = await Guide(language);

        var menu = Regex.Match(Section(page, "window"), "<dd>(.*?)</dd>").Groups[1].Value;
        menu.ShouldContain($"<strong>{words["MenuItems"]}</strong>", Case.Sensitive);
        // The first sentence is the list of the entries. One label holds another ("Support" is in "Support on
        // GoFundMe"), so they are compared one by one.
        var entries = Regex.Split(Regex.Match(menu, "^[^.。]*").Value, ", |、| and | und | et | e |和")
            .Select(entry => entry.Trim('„', '“', '”'));
        entries.ShouldBe([
            words["Overview"], sixProfiles, words["Sites"], words["Settings"], words["Alerts"], words["Logs"],
            words["SupportPage"], words["SupportGoFundMe"]
        ]);
        // The card's box is named otherwise than the menu's entry: the guide says which entry it is.
        var card = Regex.Match(Section(page, "settings"), $"<li><strong>{words["MenuItems"]}</strong>.*?</li>").Value;
        foreach (var key in new[]
                 {
                     "MenuItemDonation", "SupportGoFundMe", "SupportPage", "SaveSettings", "Settings"
                 })
            card.ShouldContain($"<strong>{words[key]}</strong>", Case.Sensitive, key);
    }

    // Both sentences are whole, so that no language can lose either: nothing else in the guide says as much.
    [Theory]
    [InlineData("en-US",
        "A mount that is not ticked is in the menu while it is connected, and leaves it when it is disconnected, " +
        "also when the server has given up a failed link it could not recover; its row on the Overview page stays " +
        "either way.",
        "An item not shown in the menu has no count or dot there.")]
    [InlineData("de-DE",
        "Eine nicht angekreuzte Montierung steht im Menü, solange sie verbunden ist, und verschwindet daraus, wenn " +
        "sie getrennt wird, auch dann, wenn der Server eine gestörte Verbindung aufgegeben hat, die er nicht " +
        "wiederherstellen konnte; ihre Zeile auf der Übersichtsseite bleibt in jedem Fall.",
        "Ein Eintrag, der nicht im Menü steht, hat dort weder Zähler noch Punkt.")]
    [InlineData("fr-FR",
        "Une monture non cochée est dans le menu tant qu’elle est connectée, et le quitte quand elle est " +
        "déconnectée, y compris quand le serveur a abandonné une liaison en défaut qu’il n’a pas pu rétablir ; sa " +
        "ligne sur la page Vue d’ensemble reste dans tous les cas.",
        "Aucun compteur ni point n’apparaît dans le menu pour un élément qui n’y est pas affiché.")]
    [InlineData("it-IT",
        "Una montatura senza spunta è nel menu finché è connessa e ne esce quando viene disconnessa, anche quando il " +
        "server ha rinunciato a un collegamento guasto che non è riuscito a ripristinare; la sua riga nella pagina " +
        "Panoramica resta in ogni caso.",
        "Per le voci non mostrate nel menu, lì non compaiono né contatore né pallino.")]
    [InlineData("zh-CN",
        "未勾选的赤道仪在连接期间显示在菜单中，断开后从菜单中消失，服务器因无法恢复故障连接而放弃时也是如此；" +
        "无论哪种情况，它在“概览”页面上的那一行都会保留。",
        "未显示在菜单中的项目，在菜单中没有计数和圆点。")]
    public async Task The_guide_says_when_a_hidden_mount_shows_and_that_a_hidden_item_has_no_count(
        string language, string hiddenMount, string noCount)
    {
        var page = await Guide(language);

        Section(page, "settings").ShouldContain(hiddenMount, Case.Sensitive);
        Section(page, "notices").ShouldContain(noCount, Case.Sensitive);
    }

    // The desktop window cannot be given a page's address, and every page but the Overview has a link or a tour to it.
    [Theory]
    [InlineData("en-US",
        "The desktop window has no address line, and no link or tour leads to the Overview page: to open" +
        " it there again, tick <strong>Overview</strong>.")]
    [InlineData("de-DE",
        "Das Desktop-Fenster hat keine Adresszeile, und zur Übersichtsseite führt weder ein Link noch " +
        "ein Rundgang: Um sie dort wieder zu öffnen, haken Sie <strong>Übersicht</strong> an.")]
    [InlineData("fr-FR",
        "La fenêtre du bureau n’a pas de barre d’adresse, et aucun lien ni aucune visite guidée ne mène " +
        "à la page Vue d’ensemble : pour l’y rouvrir, cochez <strong>Vue d’ensemble</strong>.")]
    [InlineData("it-IT",
        "La finestra del desktop non ha una barra degli indirizzi, e nessun link o visita guidata porta " +
        "alla pagina Panoramica: per riaprirla lì, spuntare <strong>Panoramica</strong>.")]
    [InlineData("zh-CN",
        "桌面窗口没有地址栏，也没有链接或导览通往“概览”页面：要在那里重新打开它，请勾选<strong>概览</strong>。")]
    public async Task The_guide_says_how_to_get_the_overview_back_in_the_desktop_window(string language, string says)
    {
        var words = Words(language);

        var card = Regex.Match(Section(await Guide(language), "settings"),
            $"<li><strong>{words["MenuItems"]}</strong>.*?</li>").Value;

        card.ShouldContain(says, Case.Sensitive);
        says.ShouldContain($"<strong>{words["Overview"]}</strong>", Case.Sensitive);
    }

    // What the guide says an application connects to must be what is registered.
    [Fact]
    public async Task The_guide_names_what_applications_connect_to()
    {
        var page = await Page("/help");

        var first = ComClasses.All.First(c => c.IsTelescope && c.Slot == 1).ProgId;
        page.ShouldContain(first);
        page.ShouldContain(ComClasses.All.First(c => c.IsTelescope && c.Slot == 6).ProgId);
        page.ShouldContain(ComClasses.All.First(c => !c.IsTelescope && c.Slot == 1).ProgId);
        foreach (var topic in new[]
                 {
                     "ASCOM only", "API only", "Shared", "STOP ALL", "Save as new site", "Import from GSServer",
                     "Flip Angle East of meridian", "5050", "settings.json", "sites.json"
                 })
            page.ShouldContain(topic);
    }

    // The Setup page and its notes send the reader to this section, and to its heading on how a program flips.
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("it-IT")]
    [InlineData("zh-CN")]
    public async Task The_section_on_the_GoTo_side_follows_the_limits_with_the_same_parts_and_both_pictures(
        string language)
    {
        var page = await Guide(language);
        const string part = "<(h3|h4|li|dt|p|svg)[ >]";

        var contents = Found(page, "<li><a href=\"help#([\\w-]+)\"");
        contents.IndexOf("goto-side").ShouldBe(contents.IndexOf("limits") + 1);
        var section = Section(page, "goto-side");
        Found(section, part).ShouldBe(Found(Section(await Guide("en-US"), "goto-side"), part));
        Found(section, "<svg [^>]*aria-label=\"[^\"]+\"[^>]*> ?<use href=\"_content/GS.Mounts.WebUI/([^\"#]+)#")
            .ShouldBe(["images/pier-sides.svg", "images/meridian-timeline.svg"]);
        foreach (var picture in new[] { "pier-sides.svg", "meridian-timeline.svg" })
            // The part of the file that the page draws.
            Source("GS.Mounts.WebUI", "wwwroot", "images", picture).ShouldContain("id=\"drawing\"");
        Found(section, "<h3>([^<]+)</h3>").ShouldContain(heading => Words(language)["TipGotoSide"].Contains(heading));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("it-IT")]
    [InlineData("zh-CN")]
    public async Task The_section_on_the_GoTo_side_explains_every_option_by_the_name_the_page_gives_it(string language)
    {
        var words = Words(language);

        var headings = Found(Section(await Guide(language), "goto-side"), "<h4>([^<]+)</h4>");

        foreach (var option in Enum.GetNames<GotoSide>()) headings.ShouldContain(words["GotoSide" + option]);
    }

    // The reader looks for these words in the log and among the notices, so they must be there as written.
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("it-IT")]
    [InlineData("zh-CN")]
    public async Task Every_log_line_and_notice_in_the_section_on_the_GoTo_side_is_one_the_server_writes(
        string language)
    {
        var section = Section(await Guide(language), "goto-side");
        var named = Found(section, "<code>([^<]+)</code>").Distinct().ToList();
        var log = Source("GS.Mounts.Core", "Pointing", "GotoSideLog.cs");
        var lines = Found(log, "Write\\(\"(\\w+)\"");
        var reasons = Enum.GetNames<SideReason>();

        // Whole lines, reasons and sides, and otherwise a field, alone or with its value.
        foreach (var name in named.Except(lines).Except(reasons).Except(["pierEast", "pierWest"]))
        {
            var field = name.Split('|');
            log.ShouldContain($"\"{field[0]}\", ", Case.Sensitive);
            if (field.Length > 1)
                Regex.IsMatch(log, $"^ +{field[1]},?\\r?$", RegexOptions.Multiline).ShouldBeTrue(name);
        }
        foreach (var name in reasons.Concat(
                     ["GotoSideDecision", "SideOfPierRequest", "MeridianHeadroom", "FlipOverdue"]))
            named.ShouldContain(name);

        var early = Regex.Match(Source("GS.Mounts.LocalServer", "Sessions", "AlertWatcher.cs"),
            "\\$\"(Meridian limit in )\\{minutes:0\\}([^\"]+)\"");
        early.Success.ShouldBeTrue("the server no longer warns of the limit in these words");
        Regex.Replace(section, "\\d+ min", "{0} min").ShouldContain(
            $"<samp>{early.Groups[1].Value}{{0}}{early.Groups[2].Value}</samp>", Case.Sensitive);
        section.ShouldContain($"<samp>{LimitWords.Passed(LimitKind.HourAngleWest)}</samp>", Case.Sensitive);
        foreach (var notice in Found(section, "<samp>([^<]+)</samp>").Where(notice => notice.Contains("hour angle")))
            new[]
            {
                LimitWords.Passed(LimitKind.HourAngleWest), LimitWords.Parking(LimitKind.HourAngleWest, "Default"),
                LimitWords.FlipRefused(PierSide.East, LimitKind.HourAngleWest)
            }.ShouldContain(notice);
    }
}
