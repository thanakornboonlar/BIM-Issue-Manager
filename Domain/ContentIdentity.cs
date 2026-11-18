using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace BIMIssueManager.AddIn.Domain
{
    internal static class ContentIdentity
    {
        internal static string Digest(Stream input)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(input));
        }

        internal static string DigestFile(string path)
        {
            using var input = File.OpenRead(path);
            return Digest(input);
        }

        internal static byte[] HashFields(string name, IEnumerable<string> values)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Identity namespace is required.");
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, new UTF8Encoding(false, true), true))
            {
                writer.Write("BIM Issue Manager identity/v1");
                writer.Write(name);
                foreach (var value in values)
                {
                    if (value == null) throw new InvalidDataException("Missing identity field.");
                    writer.Write(value.Replace("\r\n", "\n").Replace('\r','\n').Normalize(NormalizationForm.FormC));
                }
            }
            bytes.Position = 0;
            using var sha = SHA256.Create();
            return sha.ComputeHash(bytes);
        }

        internal static Guid Id(string name, params string[] fields) =>
            new Guid(HashFields(name, fields).Take(16).ToArray());
    }
}
