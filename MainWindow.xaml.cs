using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SYXStudio;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<string> patches = new();
    private byte[]? bank;
    private string? loadedPath;
    private const int HeaderLength = 6;
    private const int VoiceSize = 128;
    private const int VoiceCount = 32;
    private const int BankDataLength = VoiceSize * VoiceCount;
    private const int NameOffset = 118;
    private const int NameLength = 10;
    private const int ExpectedLength = HeaderLength + BankDataLength + 2;

    public MainWindow()
    {
        InitializeComponent();
        PatchList.ItemsSource = patches;
    }

    private void OpenBank_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Open DX7 / SMK-37 PRO SysEx bank", Filter = "SysEx bank (*.syx)|*.syx|All files (*.*)|*.*" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var bytes = File.ReadAllBytes(dialog.FileName);
            ValidateBank(bytes);
            bank = bytes;
            loadedPath = dialog.FileName;
            RefreshPatchList();
            PatchList.SelectedIndex = 0;
            FileLabel.Text = System.IO.Path.GetFileName(loadedPath);
            StatusText.Text = $"Loaded {VoiceCount} patches · {bytes.Length:N0} bytes";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Cannot open SYX bank", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static void ValidateBank(byte[] data)
    {
        if (data.Length != ExpectedLength)
            throw new InvalidDataException($"This is not a supported 32-voice DX7 bank. Expected {ExpectedLength} bytes, got {data.Length}.");
        if (data[0] != 0xF0 || data[1] != 0x43 || data[3] != 0x09 || data[4] != 0x20 || data[5] != 0x00 || data[^1] != 0xF7)
            throw new InvalidDataException("Unsupported SysEx format. Expected a Yamaha DX7 32-voice bank (F0 43 ... 09 20 00 ... F7).");
        for (int i = HeaderLength; i < data.Length - 2; i++)
            if (data[i] > 0x7F) throw new InvalidDataException($"Invalid 7-bit SysEx data at byte {i}.");
        byte expected = CalculateChecksum(data.AsSpan(HeaderLength, BankDataLength));
        if (data[HeaderLength + BankDataLength] != expected)
            throw new InvalidDataException($"Bank checksum is invalid. Expected {expected:X2}, found {data[HeaderLength + BankDataLength]:X2}.");
    }

    private static byte CalculateChecksum(ReadOnlySpan<byte> payload)
    {
        int sum = 0;
        foreach (byte value in payload) sum += value;
        return (byte)((128 - (sum & 0x7F)) & 0x7F);
    }

    private string ReadPatchName(int index)
    {
        if (bank == null) return "";
        int start = HeaderLength + index * VoiceSize + NameOffset;
        return System.Text.Encoding.ASCII.GetString(bank, start, NameLength).Trim();
    }

    private void RefreshPatchList()
    {
        patches.Clear();
        for (int i = 0; i < VoiceCount; i++) patches.Add($"{i + 1:00}  {ReadPatchName(i)}");
    }

    private void PatchList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        int index = PatchList.SelectedIndex;
        if (bank == null || index < 0) return;
        string name = ReadPatchName(index);
        SelectedName.Text = name;
        NameInput.Text = name;
        PatchInfo.Text = $"Patch {index + 1} of 32 · DX7 voice data · {VoiceSize} bytes";
        ValidationText.Text = "Valid Yamaha DX7 32-voice bank. Header, 7-bit data and checksum verified.";
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        int index = PatchList.SelectedIndex;
        if (bank == null || index < 0) { StatusText.Text = "Open a bank and select a patch first."; return; }
        string name = NameInput.Text.Trim().ToUpperInvariant();
        if (name.Length == 0) { MessageBox.Show("Enter a patch name.", "Patch name"); return; }
        if (name.Any(c => c < 32 || c > 126)) { MessageBox.Show("Use standard ASCII characters only.", "Patch name"); return; }
        name = name.PadRight(NameLength, ' ');
        int start = HeaderLength + index * VoiceSize + NameOffset;
        var nameBytes = System.Text.Encoding.ASCII.GetBytes(name);
        Array.Copy(nameBytes, 0, bank!, start, NameLength);
        bank![HeaderLength + BankDataLength] = CalculateChecksum(bank.AsSpan(HeaderLength, BankDataLength));
        RefreshPatchList();
        PatchList.SelectedIndex = index;
        StatusText.Text = $"Renamed patch {index + 1}. Export the bank to save your changes.";
    }

    private void ExportBank_Click(object sender, RoutedEventArgs e)
    {
        if (bank == null) { StatusText.Text = "Open a compatible bank first."; return; }
        var dialog = new SaveFileDialog { Title = "Export DX7 SysEx bank", Filter = "SysEx bank (*.syx)|*.syx", DefaultExt = ".syx", FileName = "My-DX7-Bank.syx" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            bank[HeaderLength + BankDataLength] = CalculateChecksum(bank.AsSpan(HeaderLength, BankDataLength));
            ValidateBank(bank);
            File.WriteAllBytes(dialog.FileName, bank);
            StatusText.Text = $"Exported valid 32-patch bank: {System.IO.Path.GetFileName(dialog.FileName)}";
            MessageBox.Show("Your DX7-compatible bank was exported with a recalculated checksum. Import it into the SMK-37 PRO using its patch import function.", "Export complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Export failed", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        bank = null; loadedPath = null; patches.Clear(); SelectedName.Text = "Open a DX7-compatible .syx bank";
        PatchInfo.Text = "No bank loaded"; NameInput.Clear(); FileLabel.Text = "No file loaded";
        ValidationText.Text = "Open a compatible DX7 voice bank to inspect its format and checksum.";
        StatusText.Text = "Bank cleared.";
    }
}