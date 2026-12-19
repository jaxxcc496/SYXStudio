using Microsoft.Win32; using NAudio.Wave; using NAudio.Midi; using System.Collections.ObjectModel; using System.Windows; using System.Windows.Controls;
namespace SYXStudio;
public partial class MainWindow : Window {
 private readonly ObservableCollection<string> samples=new(); private WaveOutEvent? output; private AudioFileReader? reader; private string? selectedPath; private MidiIn? midiIn;
 public MainWindow(){InitializeComponent();SampleList.ItemsSource=samples;}
 private void Import_Click(object sender,RoutedEventArgs e){var d=new OpenFileDialog{Title="Import audio samples",Filter="Supported audio|*.wav;*.mp3|WAV|*.wav|MP3|*.mp3",Multiselect=true};if(d.ShowDialog()!=true)return;foreach(var f in d.FileNames)if(!samples.Contains(f))samples.Add(f);StatusText.Text=$"{d.FileNames.Length} file(s) imported";if(SampleList.SelectedIndex<0&&samples.Count>0)SampleList.SelectedIndex=0;}
 private void SampleList_SelectionChanged(object sender,SelectionChangedEventArgs e){if(SampleList.SelectedItem is not string p)return;selectedPath=p;SelectedName.Text=System.IO.Path.GetFileName(p);try{using var info=new AudioFileReader(p);FileInfo.Text=$"{info.WaveFormat.SampleRate} Hz · {info.WaveFormat.Channels} channel(s) · {info.TotalTime:mm\\:ss}";}catch(Exception ex){FileInfo.Text="Could not read audio: "+ex.Message;}StopPlayback();}
 private void Play_Click(object sender,RoutedEventArgs e){if(selectedPath is null){StatusText.Text="Import and select an audio file first.";return;}try{StopPlayback();reader=new AudioFileReader(selectedPath);output=new WaveOutEvent();output.Init(reader);output.Play();StatusText.Text="Playing: "+System.IO.Path.GetFileName(selectedPath);}catch(Exception ex){StatusText.Text="Playback error: "+ex.Message;}}
 private void Stop_Click(object sender,RoutedEventArgs e)=>StopPlayback();
 private void StopPlayback(){output?.Stop();output?.Dispose();output=null;reader?.Dispose();reader=null;}
 private void Remove_Click(object sender,RoutedEventArgs e){if(SampleList.SelectedItem is string p)samples.Remove(p);selectedPath=null;SelectedName.Text="Select a sample";FileInfo.Text="WAV · MP3";StopPlayback();}
 private void Midi_Click(object sender,RoutedEventArgs e){try{if(MidiIn.NumberOfDevices==0){StatusText.Text="No MIDI input found. Connect a MIDI keyboard.";return;}var labels=Enumerable.Range(0,MidiIn.NumberOfDevices).Select(i=>$"{i}: {MidiIn.DeviceInfo(i).ProductName}").ToArray();var picker=new MidiPicker(labels){Owner=this};if(picker.ShowDialog()!=true)return;midiIn?.Stop();midiIn?.Dispose();midiIn=new MidiIn(picker.SelectedIndex);midiIn.MessageReceived+=(_,a)=>{if(a.MidiEvent is NoteOnEvent n&&n.Velocity>0)Dispatcher.Invoke(()=>StatusText.Text=$"MIDI note received: {n.NoteNumber} · velocity {n.Velocity}");};midiIn.Start();StatusText.Text="MIDI input connected: "+MidiIn.DeviceInfo(picker.SelectedIndex).ProductName;}catch(Exception ex){StatusText.Text="MIDI error: "+ex.Message;}}

 private void ExportSyx_Click(object sender,RoutedEventArgs e)
 {
  var editor=new SyxMessageEditor { Owner=this };
  if(editor.ShowDialog()!=true)return;
  try
  {
   var parts=System.Text.RegularExpressions.Regex.Split(editor.HexText.Trim(), @"[\\s,;]+").Where(p=>p.Length>0).ToArray();
   var data=parts.Select(p=>Convert.ToByte(p.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?p[2..]:p,16)).ToArray();
   if(data.Length<2||data[0]!=0xF0||data[^1]!=0xF7)throw new InvalidOperationException("A SysEx message must start with F0 and end with F7.");
   if(data.Skip(1).Take(data.Length-2).Any(b=>b>0x7F))throw new InvalidOperationException("Bytes between F0 and F7 must be 00–7F for a standard MIDI SysEx message.");
   var save=new SaveFileDialog{Title="Export System Exclusive file",Filter="SysEx files (*.syx)|*.syx",FileName="MyPatch.syx",DefaultExt=".syx"};
   if(save.ShowDialog()!=true)return;
   System.IO.File.WriteAllBytes(save.FileName,data);
   StatusText.Text=$"Exported {data.Length} bytes to {System.IO.Path.GetFileName(save.FileName)}";
   MessageBox.Show("SYX file created. Note: this is a raw custom SysEx message. A synthesizer will only recognize it if the message matches that device's SysEx specification.","SYX Studio",MessageBoxButton.OK,MessageBoxImage.Information);
  }
  catch(Exception ex){MessageBox.Show("Could not export SYX: "+ex.Message,"SYX export",MessageBoxButton.OK,MessageBoxImage.Warning);}
 }

 protected override void OnClosed(EventArgs e){StopPlayback();midiIn?.Stop();midiIn?.Dispose();base.OnClosed(e);}
}

public sealed class SyxMessageEditor:Window
{
 private readonly TextBox input=new();
 public string HexText=>input.Text;
 public SyxMessageEditor()
 {
  Title="Create a SysEx message";Width=560;Height=300;WindowStartupLocation=WindowStartupLocation.CenterOwner;ResizeMode=ResizeMode.NoResize;
  var panel=new StackPanel{Margin=new Thickness(18)};
  panel.Children.Add(new TextBlock{Text="Enter SysEx bytes in hexadecimal (separated by spaces):",FontWeight=FontWeights.SemiBold});
  input.Text="F0 7D 01 F7";input.Margin=new Thickness(0,12,0,10);input.Padding=new Thickness(8);input.FontFamily=new System.Windows.Media.FontFamily("Consolas");input.FontSize=16;
  panel.Children.Add(input);
  panel.Children.Add(new TextBlock{Text="Example: F0 7D 01 F7. F0 starts the message and F7 ends it. 7D is reserved for non-commercial / educational use; it is not a universal synth patch ID.",TextWrapping=TextWrapping.Wrap,Foreground=System.Windows.Media.Brushes.DarkGray,Margin=new Thickness(0,0,0,14)});
  var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
  var cancel=new Button{Content="Cancel",Padding=new Thickness(14,7,14,7),Margin=new Thickness(0,0,8,0)};cancel.Click+=(_,_)=>DialogResult=false;
  var ok=new Button{Content="Export...",Padding=new Thickness(14,7,14,7),IsDefault=true};ok.Click+=(_,_)=>DialogResult=true;
  buttons.Children.Add(cancel);buttons.Children.Add(ok);panel.Children.Add(buttons);Content=panel;
 }
}

public sealed class MidiPicker:Window{private readonly ComboBox combo=new();public int SelectedIndex=>combo.SelectedIndex;public MidiPicker(string[] devices){Title="Select MIDI input";Width=380;Height=170;WindowStartupLocation=WindowStartupLocation.CenterOwner;var p=new StackPanel{Margin=new Thickness(16)};p.Children.Add(new TextBlock{Text="Choose your MIDI keyboard:"});combo.ItemsSource=devices;combo.SelectedIndex=0;combo.Margin=new Thickness(0,10,0,10);p.Children.Add(combo);var b=new Button{Content="Connect",Padding=new Thickness(12,6,12,6),HorizontalAlignment=HorizontalAlignment.Right};b.Click+=(_,_)=>DialogResult=true;p.Children.Add(b);Content=p;}}