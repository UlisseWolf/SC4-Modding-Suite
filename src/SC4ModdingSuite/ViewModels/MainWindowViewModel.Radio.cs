using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// SC4Radio-Station packs - see <see cref="RadioStationPack"/>.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeRadioCommands()
    {
        CleanRadioSongListCommand = new RelayCommand(_ => CleanRadioSongList(), _ => IsRadioPack);
        ApplyRadioStationNameCommand = new RelayCommand(_ => ApplyRadioStationName());
        CheckRadioPackCommand = new RelayCommand(_ => CheckRadioPack());
    }

    // ---------------------------------------------------------------
    // SC4Radio-Station station packs (.sc4radio) - see Models/RadioStationPack. Songs play
    // through the PLAY/STOP toolbar (Mp3Player), the logo shows in the image preview, the
    // song list is editable text, and the RADIO PACK toolbar adds MP3 files with the next
    // free instance and their song list line.
    // ---------------------------------------------------------------

    private bool _isRadioPack;

    /// <summary>True when the open package is a station pack: a .sc4radio file, or any package with pack entries.</summary>
    public bool IsRadioPack
    {
        get => _isRadioPack;
        private set
        {
            if (SetField(ref _isRadioPack, value))
            {
                CleanRadioSongListCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public RelayCommand CleanRadioSongListCommand { get; private set; } = null!;

    public RelayCommand ApplyRadioStationNameCommand { get; private set; } = null!;
    public RelayCommand CheckRadioPackCommand { get; private set; } = null!;

    private string _radioStationName = string.Empty;

    /// <summary>Station name stored in the pack (0x5AD10CA7), edited in the RADIO STATION toolbar.</summary>
    public string RadioStationName
    {
        get => _radioStationName;
        set => SetField(ref _radioStationName, value ?? string.Empty);
    }

    // Path of the last package switched to the Radio Station editor automatically when opened.
    private string? _radioAutoModePath;

    private void UpdateIsRadioPack()
    {
        IsRadioPack = RadioStationPack.IsPackPath(_service.CurrentPath)
                      || _service.Entries.Any(e => RadioStationPack.IsPackType(e.TGI.TypeID));

        var nameEntry = _service.Entries.FirstOrDefault(e => e.TGI.TypeID == RadioStationPack.TypeStationName);
        RadioStationName = nameEntry is null
            ? string.Empty
            : Encoding.UTF8.GetString(RawEntryBytes.GetDecompressed(nameEntry) ?? Array.Empty<byte>()).TrimStart('\uFEFF').Trim();

        // A .sc4radio file opens in the Radio Station editor (once per file, so the user can switch away).
        var path = _service.CurrentPath;
        if (RadioStationPack.IsPackPath(path) && !string.Equals(path, _radioAutoModePath, StringComparison.OrdinalIgnoreCase) && IsSc4EditorMode)
        {
            _radioAutoModePath = path;
            IsRadioEditorMode = true;
        }
    }

    /// <summary>"APPLY" next to the station name: writes the name entry (created if missing).</summary>
    private void ApplyRadioStationName()
    {
        var name = RadioStationName.Trim();
        if (!_service.HasOpenFile || name.Length == 0)
        {
            StatusMessage = "Type a station name first.";
            return;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(name);
            var existing = _service.Entries.FirstOrDefault(e => e.TGI.TypeID == RadioStationPack.TypeStationName);
            if (existing is null)
            {
                _service.AddNewEntry(TgiFactory.Exact(RadioStationPack.TypeStationName, RadioStationPack.Group, 0), bytes, compress: false);
            }
            else
            {
                _service.ReplaceEntryBytes(existing, bytes);
            }

            ReloadEntries();
            StatusMessage = $"Station name set to '{name}' - remember to save the package.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error setting the station name: {ex.Message}";
        }
    }

    /// <summary>"CHECK PACK": reports what would stop SC4Radio-Station from playing part of the pack.</summary>
    private void CheckRadioPack()
    {
        var problems = RadioPackProblems();
        var counts = string.Join(", ", RadioStationPack.Kinds.Select(k =>
            $"{_service.Entries.Count(e => e.TGI.TypeID == k.Type)} {k.Label}"));
        StatusMessage = problems.Count == 0
            ? $"Station pack OK: {counts}."
            : $"Station pack ({counts}): {problems.Count} problem(s) - {string.Join(" ", problems)}";
    }

    /// <summary>
    /// "SET LOGO..." (RADIO PACK toolbar): stores the image as the pack's logo
    /// (0x5AD10CA2 / 0x5AD10CA3 / 0, uncompressed), replacing the current one.
    /// </summary>
    public void SetRadioLogo(string path)
    {
        if (!_service.HasOpenFile)
        {
            return;
        }

        try
        {
            var original = File.ReadAllBytes(path);
            if (RadioStationPack.ImageExtension(original) is null)
            {
                StatusMessage = $"{Path.GetFileName(path)} is not a PNG, JPEG, BMP or GIF image.";
                return;
            }

            var logo = RadioLogo.Normalize(original);
            var bytes = logo.Bytes;

            var existing = _service.Entries.FirstOrDefault(e => e.TGI.TypeID == RadioStationPack.TypeLogo && e.TGI.GroupID == RadioStationPack.Group);
            if (existing is null)
            {
                _service.AddNewEntry(TgiFactory.Exact(RadioStationPack.TypeLogo, RadioStationPack.Group, 0), bytes, compress: false);
            }
            else
            {
                _service.ReplaceEntryBytes(existing, bytes);
            }

            ReloadEntries();
            var logoVm = Entries.FirstOrDefault(e => e.Entry.TGI.TypeID == RadioStationPack.TypeLogo);
            if (logoVm is not null)
            {
                SelectedEntry = logoVm;
            }

            StatusMessage = logo.Resized
                ? $"Station logo set from {Path.GetFileName(path)}: resized from {logo.OriginalWidth} x {logo.OriginalHeight} to {RadioLogo.Size} x {RadioLogo.Size} PNG ({bytes.Length:N0} bytes) - remember to save the package."
                : $"Station logo set from {Path.GetFileName(path)} ({RadioLogo.Size} x {RadioLogo.Size} PNG, {bytes.Length:N0} bytes) - remember to save the package.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error setting the logo: {ex.Message}";
        }
    }

    private DBPFEntry? RadioSongListEntry() =>
        _service.Entries.FirstOrDefault(e => e.TGI.TypeID == RadioStationPack.TypeSongList && e.TGI.GroupID == RadioStationPack.Group);

    private byte[]? RadioSongListBytes()
    {
        var entry = RadioSongListEntry();
        return entry is null ? null : RawEntryBytes.GetDecompressed(entry);
    }

    /// <summary>Problems that would stop SC4Radio-Station from playing part of the open pack (empty when it is fine).</summary>
    public List<string> RadioPackProblems()
    {
        var entries = _service.Entries
            .Where(e => RadioStationPack.IsPackType(e.TGI.TypeID))
            .Select(e => new RadioStationPack.PackEntry(e.TGI.TypeID, e.TGI.GroupID, e.TGI.InstanceID, e.IsCompressed, StoredEntrySize.Of(e)))
            .ToList();
        return RadioStationPack.Validate(entries, RadioSongListBytes());
    }

    private void LoadRadioPackPreview()
    {
        if (SelectedEntry is null)
        {
            return;
        }

        var tgi = SelectedEntry.Entry.TGI;
        try
        {
            if (RadioStationPack.IsAudioType(tgi.TypeID))
            {
                var bytes = RawEntryBytes.GetDecompressed(SelectedEntry.Entry);
                if (RadioStationPack.LooksLikeMp3(bytes))
                {
                    _currentMp3Bytes = bytes;
                }
            }
            else if (tgi.TypeID == RadioStationPack.TypeSongList)
            {
                var problems = RadioPackProblems();
                StatusMessage = problems.Count == 0
                    ? "Station pack: every audio entry has its song list line."
                    : $"Station pack: {problems.Count} problem(s) - {string.Join(" ", problems.Take(3))}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error reading the station pack entry: {ex.Message}";
        }

        OnPropertyChanged(nameof(HasAudioPlayback));
        PlayWavCommand.RaiseCanExecuteChanged();
        StopWavCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// "ADD MP3..." (RADIO PACK toolbar): adds each file as a new uncompressed entry of
    /// <paramref name="kind"/>, with the next free instance (so new songs keep the file's
    /// order), and writes its file name into the song list (created if missing).
    /// </summary>
    public void AddRadioAudioFiles(RadioStationPack.Kind kind, IReadOnlyList<string> paths)
    {
        if (!_service.HasOpenFile || paths.Count == 0)
        {
            return;
        }

        try
        {
            var names = RadioStationPack.ParseSongList(RadioSongListBytes());
            var used = _service.Entries.Where(e => RadioStationPack.IsAudioType(e.TGI.TypeID)).Select(e => e.TGI.InstanceID)
                .Concat(names.Keys).ToList();
            var type = RadioStationPack.TypeOf(kind);
            var added = 0;
            var notMp3 = new List<string>();

            foreach (var path in paths)
            {
                var bytes = File.ReadAllBytes(path);
                if (!RadioStationPack.LooksLikeMp3(bytes))
                {
                    notMp3.Add(Path.GetFileName(path));
                    continue;
                }

                var instance = RadioStationPack.NextInstance(used);
                used.Add(instance);
                _service.AddNewEntry(TgiFactory.Exact(type, RadioStationPack.Group, instance), bytes, compress: false);
                names[instance] = Path.GetFileName(path);
                added++;
            }

            if (added > 0)
            {
                WriteRadioSongList(names);
                EnsureRadioStationName();
            }

            UpdateIsRadioPack();
            ReloadEntries();
            StatusMessage = $"Added {added} {kind} file(s) to the station pack (remember to save the package)."
                            + (notMp3.Count > 0 ? $" Skipped, not MP3: {string.Join(", ", notMp3)}." : string.Empty);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error adding MP3 files: {ex.Message}";
        }
    }

    /// <summary>"CLEAN SONG LIST": drops the lines of audio entries that no longer exist, and reports entries with no line.</summary>
    private void CleanRadioSongList()
    {
        try
        {
            var names = RadioStationPack.ParseSongList(RadioSongListBytes());
            var audio = _service.Entries.Where(e => RadioStationPack.IsAudioType(e.TGI.TypeID)).Select(e => e.TGI.InstanceID).ToHashSet();
            var removed = names.Keys.Where(i => !audio.Contains(i)).ToList();
            foreach (var instance in removed)
            {
                names.Remove(instance);
            }

            var unnamed = audio.Count(i => !names.ContainsKey(i));
            if (removed.Count > 0)
            {
                WriteRadioSongList(names);
                ReloadEntries();
            }

            StatusMessage = $"Song list: removed {removed.Count} line(s) without an audio entry"
                            + (unnamed > 0 ? $"; {unnamed} audio entr(y/ies) have no line - add \"<instance hex><TAB><file name>.mp3\" to the song list." : ".");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error cleaning the song list: {ex.Message}";
        }
    }

    /// <summary>Adds the station name entry if the pack has none: the file name, or "New Station" for a new package (editable afterwards).</summary>
    private void EnsureRadioStationName()
    {
        if (_service.Entries.Any(e => e.TGI.TypeID == RadioStationPack.TypeStationName))
        {
            return;
        }

        var name = _service.CurrentPath is { } path ? Path.GetFileNameWithoutExtension(path) : "New Station";
        _service.AddNewEntry(TgiFactory.Exact(RadioStationPack.TypeStationName, RadioStationPack.Group, 0), Encoding.UTF8.GetBytes(name), compress: false);
    }

    private void WriteRadioSongList(IEnumerable<KeyValuePair<uint, string>> names)
    {
        var bytes = RadioStationPack.FormatSongList(names);
        var existing = RadioSongListEntry();
        if (existing is null)
        {
            _service.AddNewEntry(TgiFactory.Exact(RadioStationPack.TypeSongList, RadioStationPack.Group, 0), bytes, compress: false);
            return;
        }

        _service.ReplaceEntryBytes(existing, bytes);
    }
}
