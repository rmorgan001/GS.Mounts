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
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// The model's details as they are typed on the back of the Points card: name, telescope, site, note and permanent pier. Save model
/// writes them; the card's Cancel drops them.
/// </summary>
public sealed class PointingDetails
{
    private Guid _model;

    public string Name { get; set; } = "";
    public string Telescope { get; set; } = "";
    public string Note { get; set; } = "";
    public bool PermanentPier { get; set; }
    public int? Site { get; set; }

    /// <summary>They have just been saved, which the page says until something else is typed.</summary>
    public bool Acknowledged { get; set; }

    /// <summary>They are being saved: nothing is to be typed, nor the button pressed again, until they are.</summary>
    public bool Saving { get; set; }

    /// <summary>Something is typed that the model does not have.</summary>
    public bool Changed(PointingModelState state) =>
        state.Models.FirstOrDefault(m => m.Id == _model) is { } model
        && ((Name, Telescope, Note, PermanentPier) != (model.Name, model.Telescope, model.Note, model.PermanentPier) || Site != model.DefaultSiteId);

    /// <summary>Takes the details of the model in use when that is another one, and otherwise leaves what is being typed.</summary>
    public void Follow(PointingModelState state)
    {
        if (state.ModelId == _model || state.Models.FirstOrDefault(m => m.Id == state.ModelId) is not { } model) return;
        (_model, Name, Telescope, Note, PermanentPier, Site) =
            (model.Id, model.Name, model.Telescope, model.Note, model.PermanentPier, model.DefaultSiteId);
    }

    /// <summary>Drops what was typed: the next <see cref="Follow"/> takes the model's own again.</summary>
    public void Forget() => (_model, Acknowledged) = (Guid.Empty, false);

    /// <summary>
    /// Writes what is typed as it stands now, off the page's own thread: the server can take a second or more over a
    /// file. What comes to be typed meanwhile is kept, and not said to be saved. Asked again meanwhile it does nothing.
    /// </summary>
    public async Task SaveAsync(IMountPanel panel, PointingModelState state)
    {
        if (Saving) return;
        Saving = true;
        try
        {
            var typed = new PointingDetails
            {
                _model = _model, Name = Name, Telescope = Telescope, Note = Note, PermanentPier = PermanentPier,
                Site = Site,
            };
            await Task.Run(() => typed.Save(panel, state));
            if ((Name, Telescope, Note, PermanentPier, Site)
                != (typed.Name, typed.Telescope, typed.Note, typed.PermanentPier, typed.Site)) return;
            // Taken afresh, as the server may have numbered a name that was in use.
            Forget();
            Acknowledged = true;
        }
        finally
        {
            Saving = false;
        }
    }

    /// <summary>Writes what was changed to the model it was typed for.</summary>
    public void Save(IMountPanel panel, PointingModelState state)
    {
        if (state.Models.FirstOrDefault(m => m.Id == _model) is not { } model) return;
        if ((Name, Telescope, Note, PermanentPier) != (model.Name, model.Telescope, model.Note, model.PermanentPier))
            panel.PointingChangeModel(model.Id, Name, Telescope, Note, PermanentPier);
        if (Site != model.DefaultSiteId) panel.PointingSetModelSite(model.Id, Site);
    }
}
