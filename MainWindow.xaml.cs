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
    private byte[]? generatedVoiceSyx;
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
        generatedVoiceSyx = null;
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
            generatedVoiceSyx = BuildSingleVoiceSyx(patchName, levels);
            generatedSyx = BuildBankSyx(generatedVoiceSyx);
            operatorRows.Clear();
            for (int i = 0; i < 6; i++) operatorRows.Add(new OperatorRow { Name = $"OPERATOR {i + 1}", Level = levels[i] });
            PatchTitle.Text = patchName;
            PatchDetails.Text = $"Estimated pitch {metrics.EstimatedFrequency:0.0} Hz · {metrics.Duration:0.0}s · {metrics.SampleRate:N0} Hz source";
            AnalysisText.Text = $"Dominant frequency: {metrics.EstimatedFrequency:0.0} Hz\nRMS level: {metrics.Rms:0.000}\nSpectral centroid: {metrics.SpectralCentroid:0} Hz\nHarmonic profile: {string.Join(" / ", levels)}";
            StatusText.Text = "DX7-compatible voice and 32-slot bank created. Export the .syx file.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Audio analysis failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private sealed record AudioMetrics(double EstimatedFrequency, double Rms, double SpectralCentroid, double Duration, int SampleRate, int[] HarmonicLevels);

    private static AudioMetrics AnalyzeAudio(string path)
    {
        using var reader = Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase)
            ? (WaveStream)new Mp3FileReader(path)
            : new WaveFileReader(path);
        var provider = reader.ToSampleProvider();
        int channels = Math.Max(1, provider.WaveFormat.Channels);
        int rate = provider.WaveFormat.SampleRate;
        const int fftSize = 4096;
        float[] input = new float[fftSize * channels];
        int read = provider.Read(input, 0, input.Length);
        int frames = read / channels;
        if (frames < 256) throw new InvalidDataException("The selected audio file is too short to analyze.");

        double[] real = new double[fftSize];
        double[] imag = new double[fftSize];
        double sumSquares = 0;
        for (int i = 0; i < frames; i++)
        {
            double mono = 0;
            for (int ch = 0; ch < channels; ch++) mono += input[i * channels + ch];
            mono /= channels;
            sumSquares += mono * mono;
            double window = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (fftSize - 1));
            real[i] = mono * window;
        }

        Fft(real, imag);
        int maxBin = Math.Min(fftSize / 2 - 1, (int)(3000.0 * fftSize / rate));
        int minBin = Math.Max(1, (int)(25.0 * fftSize / rate));
        int peakBin = minBin;
        double peak = 0, weighted = 0, total = 0;
        double[] magnitudes = new double[fftSize / 2];
        for (int bin = 1; bin <= maxBin; bin++)
        {
            double magnitude = Math.Sqrt(real[bin] * real[bin] + imag[bin] * imag[bin]);
            magnitudes[bin] = magnitude;
            double hz = (double)bin * rate / fftSize;
            weighted += hz * magnitude;
            total += magnitude;
            if (bin >= minBin && magnitude > peak) { peak = magnitude; peakBin = bin; }
        }

        double frequency = (double)peakBin * rate / fftSize;
        double centroid = total > 0 ? weighted / total : frequency;
        int[] harmonics = new int[6];
        for (int h = 1; h <= 6; h++)
        {
            int bin = (int)Math.Round(frequency * h * fftSize / rate);
            double relative = bin > 0 && bin < magnitudes.Length && peak > 0 ? magnitudes[bin] / peak : 0;
            double db = relative > 0 ? 20.0 * Math.Log10(relative) : -72.0;
            harmonics[h - 1] = Math.Clamp((int)Math.Round(99 + db * 1.25), 0, 99);
        }

        return new AudioMetrics(frequency, Math.Sqrt(sumSquares / frames), centroid,
            reader.TotalTime.TotalSeconds, rate, harmonics);
    }

    private static void Fft(double[] real, double[] imag)
    {
        int n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (real[i], real[j]) = (real[j], real[i]); (imag[i], imag[j]) = (imag[j], imag[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2.0 * Math.PI / len;
            double wLenR = Math.Cos(angle), wLenI = Math.Sin(angle);
            for (int i = 0; i < n; i += len)
            {
                double wr = 1, wi = 0;
                for (int j = 0; j < len / 2; j++)
                {
                    int even = i + j, odd = even + len / 2;
                    double tr = real[odd] * wr - imag[odd] * wi;
                    double ti = real[odd] * wi + imag[odd] * wr;
                    real[odd] = real[even] - tr; imag[odd] = imag[even] - ti;
                    real[even] += tr; imag[even] += ti;
                    double nextWr = wr * wLenR - wi * wLenI;
                    wi = wr * wLenI + wi * wLenR; wr = nextWr;
                }
            }
        }
    }

    private static int[] BuildOperatorLevels(AudioMetrics metrics) => metrics.HarmonicLevels;
    
    private static string CleanPatchName(string? value)
    {
        string name = new string((value ?? "AUDIO FM").ToUpperInvariant().Where(c => c >= 32 && c <= 126).Take(10).ToArray()).Trim();
        return (name.Length == 0 ? "AUDIO FM" : name).PadRight(10, ' ');
    }

    private static byte[] BuildSingleVoiceSyx(string name, int[] levels)
    {
        // Yamaha DX7 single-voice dump: 155 parameter bytes, checksum, 163 bytes total.
        // Operator order in the transmitted voice data is OP6 through OP1.
        byte[] voice = new byte[155];
        for (int op = 0; op < 6; op++)
        {
            int p = op * 21;
            int harmonic = 6 - op;
            voice[p + 0] = 99; voice[p + 1] = 75; voice[p + 2] = 55; voice[p + 3] = 45;
            voice[p + 4] = 99; voice[p + 5] = 78; voice[p + 6] = 60; voice[p + 7] = 0;
            voice[p + 8] = 39; // keyboard scaling breakpoint C3
            voice[p + 9] = 0; voice[p + 10] = 0;
            voice[p + 11] = 0; voice[p + 12] = 0;
            voice[p + 13] = 0; voice[p + 14] = 0; voice[p + 15] = 0;
            voice[p + 16] = (byte)levels[harmonic - 1];
            voice[p + 17] = 0; // ratio mode
            voice[p + 18] = (byte)harmonic;
            voice[p + 19] = 0;
            voice[p + 20] = 7; // neutral detune
        }

        // Pitch envelope and common DX7 voice parameters (offsets 126..154).
        voice[126] = 99; voice[127] = 99; voice[128] = 99; voice[129] = 99;
        voice[130] = 50; voice[131] = 50; voice[132] = 50; voice[133] = 50;
        voice[134] = 31; // algorithm 32: six independent carriers
        voice[135] = 0;  // feedback
        voice[136] = 1;  // oscillator sync
        voice[137] = 35; voice[138] = 0; voice[139] = 0; voice[140] = 0;
        voice[141] = 1; voice[142] = 0; voice[143] = 3; voice[144] = 24;
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(voice, 145);

        byte[] message = new byte[163];
        message[0] = 0xF0; message[1] = 0x43; message[2] = 0x00;
        message[3] = 0x00; message[4] = 0x01; message[5] = 0x1B;
        Array.Copy(voice, 0, message, 6, 155);
        message[161] = (byte)((-voice.Sum(x => x)) & 0x7F);
        message[162] = 0xF7;
        return message;
    }

    private static byte[] BuildBankSyx(byte[] singleVoiceMessage)
    {
        // DX7 32-voice bank: 4096 packed data bytes + Yamaha header/checksum/EOX.
        byte[] bank = new byte[4096];
        byte[] voice = new byte[155];
        Array.Copy(singleVoiceMessage, 6, voice, 0, 155);

        for (int slot = 0; slot < 32; slot++)
        {
            int dest = slot * 128;
            for (int op = 0; op < 6; op++)
            {
                int src = op * 21;
                int dst = dest + op * 17;
                Array.Copy(voice, src, bank, dst, 11);
                bank[dst + 11] = (byte)((voice[src + 11] & 0x03) | ((voice[src + 12] & 0x03) << 2));
                bank[dst + 12] = (byte)((voice[src + 20] & 0x0F) | ((voice[src + 13] & 0x07) << 4));
                bank[dst + 13] = (byte)((voice[src + 14] & 0x03) | ((voice[src + 15] & 0x07) << 2));
                bank[dst + 14] = voice[src + 16];
                bank[dst + 15] = (byte)(((voice[src + 18] & 0x1F) << 1) | (voice[src + 17] & 0x01));
                bank[dst + 16] = voice[src + 19];
            }

            int common = dest + 102;
            Array.Copy(voice, 126, bank, common, 8);
            bank[common + 8] = voice[134];
            bank[common + 9] = (byte)((voice[135] & 0x07) | ((voice[136] & 0x01) << 3));
            Array.Copy(voice, 137, bank, common + 10, 4);
            bank[common + 14] = (byte)(((voice[143] & 0x07) << 4) | ((voice[142] & 0x07) << 1) | (voice[141] & 0x01));
            bank[common + 15] = voice[144];
            Array.Copy(voice, 145, bank, common + 16, 10);
        }

        byte[] message = new byte[4104];
        message[0] = 0xF0; message[1] = 0x43; message[2] = 0x00;
        message[3] = 0x09; message[4] = 0x20; message[5] = 0x00;
        Array.Copy(bank, 0, message, 6, bank.Length);
        message[4102] = (byte)((-bank.Sum(x => (int)x)) & 0x7F);
        message[4103] = 0xF7;
        return message;
    }

    private void ExportPatch_Click(object sender, RoutedEventArgs e)
    {
        if (generatedSyx == null)
        {
            MessageBox.Show("Load audio and create an FM patch first.", "No patch to export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dialog = new SaveFileDialog { Title = "Export generated SMK-37 PRO bank", Filter = "SysEx patch (*.syx)|*.syx", DefaultExt = ".syx", FileName = "SMK37-Audio-Bank.syx" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllBytes(dialog.FileName, generatedSyx);
            StatusText.Text = $"Exported {Path.GetFileName(dialog.FileName)} · {generatedSyx.Length} bytes";
            MessageBox.Show("A 4104-byte Yamaha DX7-compatible 32-voice bank was exported. All 32 slots contain the generated sound so it is available whichever program slot is selected. The sound is an approximation of the source audio.", "Export complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Export failed", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}