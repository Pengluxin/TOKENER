using System;
using System.IO;
using System.Text;

namespace TOKENER
{
    internal static class AtomicFile
    {
        // Flush a sibling file, then commit. Never truncate a working file on a failed write.
        internal static void Write(string path, string content, bool bom, bool overwrite)
        {
            string temp=Path.Combine(Path.GetDirectoryName(path),".tokener-"+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    using (var writer=new StreamWriter(file,new UTF8Encoding(bom),4096,true))
                        writer.Write(content);
                    file.Flush(true);
                }
                if (overwrite && File.Exists(path))
                {
                    if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                        throw new IOException("无法覆盖链接文件。");
                    File.Replace(temp,path,null);
                }
                else File.Move(temp,path);
            }
            finally
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
