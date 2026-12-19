using Microsoft.Win32;
using NAudio.Wave;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;

namespace SYXStudio;

public partial class MainWindow : Window
{
    private string? audioPath;
    private byte[]? generatedSyx;
    private readonly ObservableCollection<OperatorRow> operatorRows = new();

    public MainWindow()
    {
        InitializeComponent();
        OperatorList.ItemsSource = operatorRows;
    }

    private sealed class OperatorRow
    {
        public string Name { get; set; } = "";
        public int Level { get; set; }
    }

    private void LoadAudio_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose source audio", Filter = "Audio files (*.wav;*.mp3)|*.wav;*.mp3|WAV files (*.wav)|*.wav|MP3 files (*.mp3)|*.mp3" };
        if (dialog.ShowDialog() != true) return;
        audioPath = dialog.FileName;
        AudioFileText.Text = Path.GetFileName(audioPath);
        AnalysisText.Text = "Audio loaded. Press ANALYZE & CREATE FM PATCH.";
        StatusText.Text = "Audio ready.";
        generatedSyx = null;
    }

    private void CreatePatch_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
        {
            MessageBox.Show("First load a WAV or MP3 audio file.", "No audio loaded", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var metrics = AnalyzeAudio(audioPath);
            int[] levels = BuildOperatorLevels(metrics);
            string patchName = CleanPatchName(PatchNameInput.Text);
            generatedSyx = BuildSingleVoiceSyx(patchName, levels, metrics.EstimatedFrequency);
            operatorRows.Clear();
            for (int i = 0; i < 6; i++) operatorRows.Add(new OperatorRow { Name = $"OPERATOR {i + 1}", Level = levels[i] });
            PatchTitle.Text = patchName;
            PatchDetails.Text = $"Estimated pitch {metrics.EstimatedFrequency:0.0} Hz · {metrics.Duration:0.0}s · {metrics.SampleRate:N0} Hz source";
            AnalysisText.Text = $"Estimated fundamental: {metrics.EstimatedFrequency:0.0} Hz\nRMS level: {metrics.Rms:0.000}\nZero-crossing rate: {metrics.ZeroCrossingRate:0.000}\nTone estimate: {(metrics.ZeroCrossingRate > 0.18 ? "bright / noisy" : "smooth / tonal")}";
            StatusText.Text = "FM approximation created. Export the .syx patch.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Audio analysis failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private sealed record AudioMetrics(double EstimatedFrequency, double Rms, double ZeroCrossingRate, double Duration, int SampleRate);

    private static AudioMetrics AnalyzeAudio(string path)
    {
        using var reader = Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase)
            ? (WaveStream)new Mp3FileReader(path)
            : new WaveFileReader(path);
        var provider = reader.ToSampleProvider();
        int channels = Math.Max(1, provider.WaveFormat.Channels);
        int rate = provider.WaveFormat.SampleRate;
        float[] buffer = new float[8192];
        double sumSquares = 0, previous = 0;
        long samples = 0, crossings = 0;
        int read;
        while ((read = provider.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < read; i += channels)
            {
                double value = Math.Clamp(buffer[i], -1.0f, 1.0f);
                sumSquares += value * value;
                if (samples > 0 && ((previous <= 0 && value > 0) || (previous >= 0 && value < 0))) crossings++;
                previous = value;
                samples++;
            }
        }
        if (samples < 2) throw new InvalidDataException("The selected audio file contains no usable samples.");
        double rms = Math.Sqrt(sumSquares / samples);
        double zcr = (double)crossings / samples;
        double frequency = Math.Clamp(zcr * rate / 2.0, 20.0, 4000.0);
        return new AudioMetrics(frequency, rms, zcr, (double)samples / rate, rate);
    }

    private static int[] BuildOperatorLevels(AudioMetrics m)
    {
        double loudness = Math.Clamp(m.Rms * 1.8, 0.12, 1.0);
        double brightness = Math.Clamp(m.ZeroCrossingRate * 3.0, 0.0, 1.0);
        return Enumerable.Range(0, 6)
            .Select(i => Math.Clamp((int)Math.Round((72 - i * 5 + brightness * (i * 3 - 4)) * loudness), 18, 90))
            .ToArray();
    }

    private static string CleanPatchName(string? value)
    {
        string name = new string((value ?? "AUDIO FM").ToUpperInvariant().Where(c => c >= 32 && c <= 126).Take(10).ToArray()).Trim();
        return (name.Length == 0 ? "AUDIO FM" : name).PadRight(10, ' ');
    }

    private static byte[] BuildSingleVoiceSyx(string name, int[] levels, double frequency)
    {
        // Yamaha DX7 single-voice dump: 155 unpacked voice bytes, checksum, 163 bytes total.
        // Six operators are ordered OP6..OP1 in the transmitted voice data.
        byte[] voice = new byte[155];
        for (int op = 0; op < 6; op++)
        {
            int p = op * 21;
            voice[p + 0] = 99; voice[p + 1] = 75; voice[p + 2] = 55; voice[p + 3] = 45;
            voice[p + 4] = 99; voice[p + 5] = 78; voice[p + 6] = 60; voice[p + 7] = 0;
            voice[p + 8] =  noteBreakPoint();
            voice[p + 9] = 0; voice[p + 10] = 0;
            voice[p + 11] = 0; voice[p + 12] = 0; voice[p + 13] = 0;
            voice[p + 14] = 0; voice[p + 15] = 0;
            voice[p + 16] = (byte)levels[5 - op];
            voice[p + 17] = 0;
            voice[p + 18] = (byte)Math.Clamp((int)Math.Round(frequency / 440.0), 1, 31);
            voice[p + 19] = 0;
            voice[p + 20] = 7;
        }
        voice[126] = 99; voice[127] = 99; voice[128] = 99; voice[129] = 99;
        voice[130] = 50; voice[131] = 50; voice[132] = 50; voice[133] = 50;
        voice[134] = 31; // Algorithm 32: six carriers
        voice[135] = 3; voice[136] = 0;
        voice[137] = 35; voice[138] = 0; voice[139] = 0; voice[140] = 0;
        voice[141] = 0; voice[142] = 0; voice[143] = 3; voice[144] = 24;
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(voice, 145);

        byte[] message = new byte[163];
        message[0] = 0xF0; message[1] = 0x43; message[2] = 0x00; message[3] = 0x00;
        message[4] = 0x01; message[5] = 0x1B;
        Array.Copy(voice, 0, message, 6, 155);
        int sum = voice.Sum(b => b);
        message[161] = (byte)((-sum) & 0x7F);
        message[162] = 0xF7;
        return message;

        static byte noteBreakPoint() => 39;
    }

    private void ExportPatch_Click(object sender, RoutedEventArgs e)
    {
        if (generatedSyx == null)
        {
            MessageBox.Show("Load audio and create an FM patch first.", "No patch to export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new SaveFileDialog { Title = "Export generated DX7 patch", Filter = "SysEx patch (*.syx)|*.syx", DefaultExt = ".syx", FileName = "Audio-FM-Patch.syx" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllBytes(dialog.FileName, generatedSyx);
            StatusText.Text = $"Exported {Path.GetFileName(dialog.FileName)} · {generatedSyx.Length} bytes";
            MessageBox.Show("A 163-byte Yamaha DX7 single-voice SysEx patch was exported. Import it into a compatible DX7/FM synthesizer, then play notes using a MIDI keyboard. The patch is an approximation of the source audio.", "Export complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Export failed", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}