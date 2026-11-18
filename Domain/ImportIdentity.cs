using System;
using System.Security.Cryptography;
using System.Text;

namespace BIMIssueManager.AddIn.Domain
{
    internal static class ImportIdentity
    {
        internal static Guid For(string source, string item)
        {
            if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(item) ||
                source.IndexOf('\0') >= 0 || item.IndexOf('\0') >= 0)
                throw new ArgumentException("Invalid legacy import identity.");
            // Frozen phase-3 encoding for persisted receipts. The separator is excluded from both fields.
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(source + "\0" + item));
            var bytes = new byte[16];
            Array.Copy(hash, bytes, bytes.Length);
            return new Guid(bytes);
        }
    }
}
