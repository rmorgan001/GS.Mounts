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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Infrastructure.Sites;

/// <summary>Stub.</summary>
public sealed class SiteManager : ISiteManager
{
    public const int CurrentVersion = 1;

    public SiteManager(string directory, ISettingsService settings, TimeProvider? time = null)
        : this(directory, settings, time, CurrentVersion, [])
    {
    }

    internal SiteManager(
        string directory, ISettingsService settings, TimeProvider? time, int version,
        IReadOnlyList<ISettingsMigration> steps) =>
        LoadMessages = [$"{directory}{settings}{time}{version}{steps}"];

    public IReadOnlyList<string> LoadMessages { get; }
    public bool IsReadOnly => false;
    public string? Warning => null;
    public event EventHandler<SiteChange>? Changed { add { } remove { } }
    public IReadOnlyList<Site> GetAll() => throw new NotImplementedException();
    public Site? Get(int id) => throw new NotImplementedException();
    public Site Create(SiteInput input) => throw new NotImplementedException();
    public Site Update(int id, SiteInput input) => throw new NotImplementedException();
    public void Delete(int id, SiteDeleteMode mode = SiteDeleteMode.RefuseIfInUse) => throw new NotImplementedException();
    public IReadOnlyList<int> SlotsUsing(int id) => throw new NotImplementedException();
    public ObservingSite? Resolve(SlotSite? setting) => setting?.Custom?.ToObservingSite();
}
