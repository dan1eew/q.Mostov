using System;
using System.Collections.Generic;

namespace q.Mostov
{
    public class DbConnectionProfile
    {
        public string Name { get; set; }
        public string Host { get; set; }
        public string Port { get; set; }
        public string Database { get; set; }
        public string User { get; set; }
        public string Password { get; set; }
        public string Schema { get; set; }

        public string BuildConnectionString() => $"Host={Host};Port={Port};Database={Database};Username={User};Password={Password};";
    }

    public class ImportTemplate
    {
        public string Name { get; set; }
        public string TableName { get; set; }
        public string FilePath { get; set; }
        public string ConnectionName { get; set; }
        public override string ToString() => Name;
    }

    public static class AppState
    {
        public static List<DbConnectionProfile> Profiles { get; } = new List<DbConnectionProfile>();
        public static List<ImportTemplate> Templates { get; } = new List<ImportTemplate>();
        public static event Action<string> StatusChanged;

        public static void AddStatus(string message) => StatusChanged?.Invoke($"[{DateTime.Now:HH:mm:ss}] {message}");
    }
}
