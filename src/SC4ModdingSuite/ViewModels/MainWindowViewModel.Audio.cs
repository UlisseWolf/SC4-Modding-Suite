using System;
using csDBPF;
using SC4ModdingSuite.Models;

namespace SC4ModdingSuite.ViewModels;

/// <summary>
/// WAV and MP3 playback of the selected entry.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private void InitializeAudioCommands()
    {
        PlayWavCommand = new RelayCommand(_ => PlayWav(), _ => HasAudioPlayback);
        StopWavCommand = new RelayCommand(_ => StopAudio(), _ => HasAudioPlayback);
    }

    // ---------------------------------------------------------------
    // WAV audio preview/playback
    // ---------------------------------------------------------------

    private byte[]? _currentWavBytes;

    public bool HasWavPreview => _currentWavBytes is not null;

    /// <summary>MP3 bytes of the selected SC4Radio pack song, played with <see cref="Mp3Player"/>.</summary>
    private byte[]? _currentMp3Bytes;

    /// <summary>True when the PLAY/STOP toolbar applies: a WAV entry or an SC4Radio MP3 entry.</summary>
    public bool HasAudioPlayback => _currentWavBytes is not null || _currentMp3Bytes is not null;

    private static void StopAudio()
    {
        WavPlayer.Stop();
        Mp3Player.Stop();
    }

    public RelayCommand PlayWavCommand { get; private set; } = null!;
    public RelayCommand StopWavCommand { get; private set; } = null!;

    /// <summary>
    /// Populates the WAV preview when the selected entry is actually a WAV. TGI Type ID
    /// 0x2026960B is <b>shared between WAV, LTEXT, and the rarer "XA" audio format</b>
    /// (confirmed both in Ilive Reader's own constants, <c>or_dat/sim015.h</c>, and in
    /// csDBPF's docs: <c>DBPFTGI.WAV</c> = "(0x2026960b, 0xaa4d1933, #)",
    /// <c>DBPFTGI.LTEXT</c> = "(0x2026960b, #, #)") - so Type ID alone previously caused
    /// LTEXT text entries to be misidentified as playable WAV audio. Fixed by additionally
    /// sniffing the decompressed bytes for the "RIFF" magic every WAV file starts with,
    /// exactly like Ilive Reader's own <c>_entry::SetFlag</c> (<c>or_dat/cl_entry.cpp</c>)
    /// does when it can't tell them apart from Group ID alone.
    /// </summary>
    private void LoadWavPreview()
    {
        if (SelectedEntry is null || !EntryTypeClassifier.IsLtextWavXaType(SelectedEntry.Entry.TGI))
        {
            return;
        }

        try
        {
            var bytes = RawEntryBytes.GetDecompressed(SelectedEntry.Entry);
            if (EntryTypeClassifier.LooksLikeRiffWav(bytes))
            {
                _currentWavBytes = bytes;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error reading WAV file: {ex.Message}";
        }

        OnPropertyChanged(nameof(HasWavPreview));
        OnPropertyChanged(nameof(ShowTextDetails));
        PlayWavCommand.RaiseCanExecuteChanged();
        StopWavCommand.RaiseCanExecuteChanged();
    }

    private void PlayWav()
    {
        if (_currentMp3Bytes is not null)
        {
            if (!Mp3Player.Play(_currentMp3Bytes))
            {
                StatusMessage = OperatingSystem.IsLinux()
                    ? "Could not play the MP3 file: install ffmpeg (ffplay), mpg123, mpv or vlc."
                    : "Could not play the MP3 file.";
            }

            return;
        }

        if (_currentWavBytes is null)
        {
            return;
        }

        if (!WavPlayer.Play(_currentWavBytes))
        {
            StatusMessage = OperatingSystem.IsLinux()
                ? "Could not play the WAV file: install 'paplay' (pulseaudio-utils), 'aplay' (alsa-utils), or ffmpeg."
                : "Could not play the WAV file.";
        }
    }
}
