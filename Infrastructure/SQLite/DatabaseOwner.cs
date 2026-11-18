using System;
using System.Data.SQLite;
using System.IO;

namespace BIMIssueManager.AddIn.Infrastructure.SQLite
{
    internal sealed class DatabaseOwner
    {
        internal Guid ModelId { get; }
        internal Guid DatabaseId { get; }
        internal string ModelPathHash { get; }
        internal string StorageHash { get; }

        internal DatabaseOwner(Guid model, Guid database, string modelPathHash, string storageHash)
        {
            ModelId = model;
            DatabaseId = database;
            ModelPathHash = modelPathHash;
            StorageHash = storageHash;
        }

        internal static DatabaseOwner Read(SQLiteConnection c, SQLiteTransaction tx = null)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT ModelId,DatabaseId,ModelPathHash,StorageHash FROM DatabaseOwner WHERE Id=1";
            using var r = cmd.ExecuteReader();
            if (!r.Read() || !Guid.TryParseExact(r.GetString(0), "D", out var model) || model == Guid.Empty ||
                !Guid.TryParseExact(r.GetString(1), "D", out var database) || database == Guid.Empty)
                throw new InvalidDataException("Invalid database ownership metadata.");
            return new DatabaseOwner(model, database, r.GetString(2), r.GetString(3));
        }

        internal bool MatchesJournalScope(System.Xml.Linq.XElement record) =>
            (string)record.Attribute("database") == DatabaseId.ToString("D") &&
            (string)record.Attribute("storage") == StorageHash;

        internal void Verify(DatabaseOwner expected)
        {
            if (ModelPathHash != expected.ModelPathHash || ModelId != expected.ModelId)
                throw new InvalidDataException("Wrong model for this database.");
            if (DatabaseId != expected.DatabaseId || StorageHash != expected.StorageHash)
                throw new InvalidDataException("Wrong database or storage location.");
        }

        internal void Write(SQLiteConnection c, SQLiteTransaction tx)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO DatabaseOwner VALUES(1,@model,@db,@path,@storage)";
            cmd.Parameters.AddWithValue("@model", ModelId.ToString("D"));
            cmd.Parameters.AddWithValue("@db", DatabaseId.ToString("D"));
            cmd.Parameters.AddWithValue("@path", ModelPathHash);
            cmd.Parameters.AddWithValue("@storage", StorageHash);
            cmd.ExecuteNonQuery();
        }
    }
}
