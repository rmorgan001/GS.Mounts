// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.Tours;

/// <summary>
/// What the tours and the wizard's guide say aloud: the server's voice, as chosen in the server settings. It is the
/// speakers of the server's computer, so only a page open on that computer has it. The tour's button is on every page,
/// the phone's too, hidden, and a page's script can call what the button offers it with any words.
/// </summary>
public static class TourSpeech
{
    /// <summary>Speaks the words, if the voice is switched on. The tours have no volume of their own: full.</summary>
    public static void Say(IServiceProvider services, string text)
    {
        var settings = services.GetService(typeof(ISettingsService)) as ISettingsService;
        if (!OnThisComputer(services) || settings?.Server.VoiceOn == false
            || services.GetService(typeof(ISpeech)) is not ISpeech speech) return;
        speech.Say(text, settings?.Server.TourVoice ?? "", 100);
    }

    /// <summary>Stops what is being said.</summary>
    public static void Silence(IServiceProvider services)
    {
        if (OnThisComputer(services)) (services.GetService(typeof(ISpeech)) as ISpeech)?.Silence();
    }

    // A page whose first request was never seen is taken for a phone's, here as everywhere.
    private static bool OnThisComputer(IServiceProvider services) =>
        services.GetService(typeof(CircuitOrigin)) is CircuitOrigin origin && !PhoneAccess.IsPhone(origin.FromNetwork);
}
