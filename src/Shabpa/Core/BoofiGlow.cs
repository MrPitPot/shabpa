namespace Shabpa.Core;

// Values measured from the original 768px art. The six halos formerly ended at
// the source bitmap edge, despite still being bright. Draw the complete circle.
internal readonly record struct BoofiGlow(double X, double Y, double Radius, byte R, byte G, byte B, byte A)
{
    internal static BoofiGlow? For(string file) => file switch
    {
        "ln-blue_b.png" => new(608, 589, 306, 76, 200, 240, 165),
        "ln-moon_b.png" => new(608, 588, 350, 217, 220, 254, 170),
        "ln-jar_b.png" => new(608, 602, 254, 213, 254, 107, 131),
        "ln-plasma_b.png" => new(608, 601, 267, 190, 130, 251, 131),
        "ln-phoenix_b.png" => new(608, 601, 318, 254, 137, 60, 136),
        "ln-sun_b.png" => new(608, 601, 331, 254, 209, 121, 165),
        _ => null
    };

    internal static bool FadeFront(string file) => file is "ln-blue.png" or "ln-moon.png" or
        "ln-jar.png" or "ln-plasma.png" or "ln-phoenix.png" or "ln-sun.png";
}
