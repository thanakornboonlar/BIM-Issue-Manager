using System;
using System.Security.Cryptography;
using System.Text;

namespace BIMIssueManager.AddIn.Domain
{
    internal static class ImportIdentity
    {
        internal static Guid For(string source, string item)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(source + "\0" + item));
            var bytes = new byte[16];
            Array.Copy(hash, bytes, bytes.Length);
            return new Guid(bytes);
        }
    }
}
