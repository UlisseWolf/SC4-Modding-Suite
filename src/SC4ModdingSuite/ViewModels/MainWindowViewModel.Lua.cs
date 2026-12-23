using System;
using System.Text;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// LUA editor: compile, run and save the selected script.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeLuaCommands()
    {
        LuaCompileCommand = new RelayCommand(_ => LuaCompile());
        LuaRunCommand = new RelayCommand(_ => LuaRun());
        LuaClearOutputCommand = new RelayCommand(_ => LuaOutput = string.Empty);
        LuaSaveCommand = new RelayCommand(_ => SaveLuaScriptToSelectedEntry(LuaCode), _ => SelectedEntry is not null);
    }

    /// <summary>
    /// Writes <paramref name="code"/> (UTF-8) back into the selected entry's raw bytes -
    /// used by the LUA Editor's "SAVE" button. Same swap-the-entry-object mechanics as
    /// <see cref="ImportIntoSelectedEntry"/> (TGI is preserved; only the payload changes).
    /// Like every other entry edit in this app, this only updates the in-memory package -
    /// the main toolbar's Save/Save As is still what writes it to disk.
    /// </summary>
    public void SaveLuaScriptToSelectedEntry(string code)
    {
        if (SelectedEntry is null)
        {
            return;
        }

        try
        {
            var bytes = Encoding.UTF8.GetBytes(code);
            var newVm = ReplaceSelectedEntryBytes(bytes);
            StatusMessage = $"LUA script saved into {newVm.TypeHex}/{newVm.GroupHex}/{newVm.InstanceHex} (remember to save the package).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error while saving LUA script: {ex.Message}";
        }
    }

    // ---------------------------------------------------------------
    // LUA Editor: inline in the main window (Grid.Column 1), only shown while
    // IsLuaEditorMode is active - see MainWindow.axaml. Loads the selected script entry's
    // text on selection; COMPILE/RUN go through Models/LuaScriptRunner (real Lua 5.0, see Native/lua50); SAVE
    // writes back into the entry via SaveLuaScriptToSelectedEntry, same as every other
    // in-place entry edit in this app.
    // ---------------------------------------------------------------

    public RelayCommand LuaCompileCommand { get; private set; } = null!;
    public RelayCommand LuaRunCommand { get; private set; } = null!;
    public RelayCommand LuaClearOutputCommand { get; private set; } = null!;
    public RelayCommand LuaSaveCommand { get; private set; } = null!;

    private string _luaCode = string.Empty;
    public string LuaCode
    {
        get => _luaCode;
        set => SetField(ref _luaCode, value);
    }

    private string _luaOutput = string.Empty;
    public string LuaOutput
    {
        get => _luaOutput;
        private set => SetField(ref _luaOutput, value);
    }

    private void LoadLuaEditorForSelectedEntry()
    {
        LuaOutput = string.Empty;

        if (SelectedEntry is null)
        {
            LuaCode = string.Empty;
            return;
        }

        // Same try/catch-and-report pattern as LoadSimplePreview/LoadWavPreview: QFS.Decompress
        // can throw on bytes it doesn't recognize as actually QFS-compressed (e.g. right after
        // SaveLuaScriptToSelectedEntry writes plain-text bytes into an entry whose IsCompressed
        // flag is still whatever it was before) - this must never crash the save/select flow.
        try
        {
            var bytes = RawEntryBytes.GetDecompressed(SelectedEntry.Entry) ?? Array.Empty<byte>();
            LuaCode = Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex)
        {
            LuaCode = string.Empty;
            StatusMessage = $"Error reading LUA script: {ex.Message}";
        }
    }

    private void AppendLuaOutput(string line)
    {
        LuaOutput = LuaOutput.Length == 0 ? line : LuaOutput + Environment.NewLine + line;
    }

    private void LuaCompile()
    {
        LuaScriptRunner.TryCompile(LuaCode, out var message);
        AppendLuaOutput($"[compile] {message}");
    }

    private void LuaRun()
    {
        AppendLuaOutput("--- run ---");
        LuaScriptRunner.TryRun(LuaCode, AppendLuaOutput, out var message);
        AppendLuaOutput($"[run] {message}");
    }
}
