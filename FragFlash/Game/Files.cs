using System;
using System.IO;

namespace FragFlash
{
    public static class Files
    {
        /// <summary>Writes a new file and then swaps it in, so a crash cannot leave half a file.</summary>
        public static void WriteAtomically(string path, string contents)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, contents);
                File.Move(temporary, path, true);
            }
            finally
            {
                try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
