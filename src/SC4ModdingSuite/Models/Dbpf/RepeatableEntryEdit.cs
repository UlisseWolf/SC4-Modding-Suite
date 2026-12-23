using System.Collections.Generic;
using System.Linq;
using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// For a dialog that stays open and can change the same entries more than once. Changing an
/// entry puts a new object in its place (see <see cref="DbpfEntryFactory"/>), so the dialog
/// needs both: the originals, to start again from the same data each time, and the entries
/// that are in the package now, to know what to replace.
/// </summary>
public sealed class RepeatableEntryEdit
{
    private readonly DbpfService _service;
    private readonly DBPFEntry[] _current;

    public RepeatableEntryEdit(DbpfService service, IEnumerable<DBPFEntry> entries)
    {
        _service = service;
        Originals = entries.ToList();
        _current = Originals.ToArray();
    }

    /// <summary>The entries as they were when the dialog opened.</summary>
    public IReadOnlyList<DBPFEntry> Originals { get; }

    /// <summary>The same entries, in the same order, as they are in the package now.</summary>
    public IReadOnlyList<DBPFEntry> Current => _current;

    public void ReplaceBytes(int position, byte[] bytes) =>
        _current[position] = _service.ReplaceEntryBytes(_current[position], bytes);

    public void ChangeGroup(int position, uint group)
    {
        var tgi = _current[position].TGI;
        _current[position] = _service.ChangeEntryTgi(
            _current[position], tgi.TypeID, group, tgi.InstanceID, randomizeGroup: false, randomizeInstance: false);
    }
}
