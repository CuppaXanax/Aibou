using SixPence;
using System.Globalization;

// Disjoint synthetic probes only. The reference never enters the audio engine.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var point = float.TryParse(Environment.GetEnvironmentVariable("PROBE_POINT"), out var parsed) ? parsed : 0;
using var output = Console.OpenStandardOutput();
var data = new float[2 * 14400];
while (Console.ReadLine() is string line)
{
    var row = line.Split(' ').Select(float.Parse).ToArray();
    var rig = new Rig(48000) { Chord = true, Switches = (int)row[0] };
    if (point > 0)
    {
        rig.Position = point;
    }

    rig.GuitarVolume = row[1];
    for (int i = 3; i < row.Length; i++)
    {
        rig.On((int)row[i], row[2]);
    }

    for (int i = 0; i < data.Length; i += 2)
    {
        data[i] = rig.Sample(out data[i + 1]);
    }

    output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan()));
}
