using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Shabpa.Core;

public static partial class ShaderDetails
{
    public static IReadOnlyList<ShaderFolder> Scan(CancellationToken token)
    {
        CleanCategory category = Cleanup.Categories().Single((CleanCategory x) => x.Id == "shader");
        string[] names = new string[5] { "DirectX ", "AMD DX", "AMD GL", "NVIDIA DX", "NVIDIA GL" };
        return category.Targets.Select((CleanTarget t, int i) => One(names[i], t.Root, token)).ToArray();
    }

}
