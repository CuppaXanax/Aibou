param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Speech
Add-Type -ReferencedAssemblies ([System.Speech.Synthesis.SpeechSynthesizer].Assembly.Location) -TypeDefinition @'
using System;
using System.IO;
using System.Speech.Synthesis;
using System.Speech.AudioFormat;

public static class Dialogue
{
    public static void Record(string destination, string voice, string line)
    {
        using (var synth = new SpeechSynthesizer())
        using (var cues = new StreamWriter(destination + ".tsv"))
        {
            synth.SelectVoice("Microsoft " + voice + " Desktop");
            // The desktop voices report viseme positions against their 16 kHz clock.
            synth.SetOutputToWaveFile(destination + ".native.wav",
                new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
            cues.WriteLine(line);
            synth.VisemeReached += (sender, e) =>
                cues.WriteLine("{0}\t{1}", e.AudioPosition.Ticks, e.Viseme);
            synth.Speak(line);
            synth.SetOutputToNull();
        }
    }
}
'@
$directory = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
[Dialogue]::Record("$directory\alarm", 'Zira', 'Pip! What happened to the emergency doughnut?')
[Dialogue]::Record("$directory\report", 'David', 'There was an emergency. So I followed the instructions.')
[Dialogue]::Record("$directory\question", 'Zira', 'What, exactly, was the emergency?')
[Dialogue]::Record("$directory\answer", 'David', 'The doughnut was about to expire.')
[Dialogue]::Record("$directory\tag", 'Zira', 'Pip. That was the date on the plate.')
foreach ($shot in 'alarm','report','question','answer','tag') {
    ffmpeg -v error -y -i "$directory\$shot.native.wav" -ar 48000 -bitexact "$directory\$shot.wav"
    if ($LASTEXITCODE) { throw "Resampling $shot failed." }
    Remove-Item -LiteralPath "$directory\$shot.native.wav"
}
