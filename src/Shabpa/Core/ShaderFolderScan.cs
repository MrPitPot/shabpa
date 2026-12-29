using System.IO;
namespace Shabpa.Core;

public static partial class ShaderDetails
{
    internal static ShaderFolder One(string name, string root, CancellationToken token, int maxEntries = 100000)
    {
        long bytes = 0L;
        int files = 0;
        int seen = 0;
        bool partial = false;
        try
        {
            DirectoryInfo dir = new DirectoryInfo(root);
            if (!dir.Exists)
            {
                return new ShaderFolder(name, 0L, 0, Exists: false, Partial: false);
            }
            if ((dir.Attributes & FileAttributes.ReparsePoint) != FileAttributes.None)
            {
                return new ShaderFolder(name, 0L, 0, Exists: true, Partial: true);
            }
            Stack<DirectoryInfo> pending = new Stack<DirectoryInfo>();
            pending.Push(dir);
            while (pending.TryPop(out var folder))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if ((folder.Attributes & FileAttributes.ReparsePoint) != FileAttributes.None)
                    {
                        partial = true;
                        continue;
                    }
                    foreach (FileSystemInfo item in folder.EnumerateFileSystemInfos())
                    {
                        token.ThrowIfCancellationRequested();
                        if (++seen > maxEntries)
                        {
                            return new ShaderFolder(name, bytes, files, Exists: true, Partial: true);
                        }
                        if ((item.Attributes & FileAttributes.ReparsePoint) != FileAttributes.None)
                        {
                            partial = true;
                        }
                        else if (item is DirectoryInfo sub)
                        {
                            pending.Push(sub);
                        }
                        else if (item is FileInfo file)
                        {
                            bytes += file.Length;
                            files++;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    partial = true;
                }
            }
        }
        catch (Exception ex2) when (ex2 is IOException || ex2 is UnauthorizedAccessException)
        {
            partial = true;
        }
        return new ShaderFolder(name, bytes, files, Exists: true, partial);
    }
}
