using Microsoft.Win32;
using Npgsql;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Xml.Linq;

namespace q.Mostov
{
    public partial class ImportWindow : Window
    {
        private DataTable _previewTable;

        public static readonly List<string> PostgresTypes = new List<string>
        {
            "text", "integer", "bigint", "numeric", "boolean", "timestamp", "date", "double precision"
        };

        public ImportWindow()
        {
            InitializeComponent();
            RefreshConnections_Click(null, null);
            RefreshTemplates();
        }

        private void RefreshConnections_Click(object sender, RoutedEventArgs e)
        {
            ConnectionsCombo.ItemsSource = null;
            ConnectionsCombo.ItemsSource = AppState.Profiles;
            if (ConnectionsCombo.Items.Count > 0 && ConnectionsCombo.SelectedIndex < 0)
                ConnectionsCombo.SelectedIndex = 0;
        }


        private void RefreshTemplates()
        {
            TemplatesCombo.ItemsSource = null;
            TemplatesCombo.ItemsSource = AppState.Templates;
        }

        private void SaveTemplate_Click(object sender, RoutedEventArgs e)
        {
            var selected = ConnectionsCombo.SelectedItem as DbConnectionProfile;
            if (selected == null || string.IsNullOrWhiteSpace(TemplateNameBox.Text)) return;
            var existing = AppState.Templates.FirstOrDefault(t => t.Name == TemplateNameBox.Text.Trim());
            var template = existing ?? new ImportTemplate();
            template.Name = TemplateNameBox.Text.Trim();
            template.TableName = TableNameBox.Text.Trim();
            template.ConnectionName = selected.Name;
            template.FilePath = StatusText.Text.StartsWith("Файл:") ? StatusText.Text.Substring(6).Split('|')[0].Trim() : string.Empty;
            if (existing == null) AppState.Templates.Add(template);
            RefreshTemplates();
            AppState.AddStatus("Сохранен шаблон: " + template.Name);
        }

        private void ApplyTemplate_Click(object sender, RoutedEventArgs e)
        {
            var t = TemplatesCombo.SelectedItem as ImportTemplate;
            if (t == null) return;
            TableNameBox.Text = t.TableName;
            var profile = AppState.Profiles.FirstOrDefault(x => x.Name == t.ConnectionName);
            if (profile != null) ConnectionsCombo.SelectedItem = profile;
            if (!string.IsNullOrWhiteSpace(t.FilePath) && File.Exists(t.FilePath))
            {
                LoadFileIntoPreview(t.FilePath);
            }
            AppState.AddStatus("Применен шаблон: " + t.Name);
        }

        private void DeleteTemplate_Click(object sender, RoutedEventArgs e)
        {
            var t = TemplatesCombo.SelectedItem as ImportTemplate;
            if (t == null) return;
            AppState.Templates.Remove(t);
            RefreshTemplates();
            AppState.AddStatus("Удален шаблон: " + t.Name);
        }

        private void TemplatesCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            var t = TemplatesCombo.SelectedItem as ImportTemplate;
            if (t != null) TemplateNameBox.Text = t.Name;
        }

        private void LoadFileIntoPreview(string filePath)
        {
            var extension = Path.GetExtension(filePath)?.ToLowerInvariant();
            _previewTable = extension == ".xml" ? LoadXml(filePath) : LoadJson(filePath);
            PreviewGrid.ItemsSource = _previewTable.DefaultView;
            TypesGrid.ItemsSource = BuildColumnMappings(_previewTable);
            StatusText.Text = $"Файл: {filePath} | строк: {_previewTable.Rows.Count}, колонок: {_previewTable.Columns.Count}";
        }
        private void Open_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Filter = "Data files|*.xml;*.json|XML|*.xml|JSON|*.json", Multiselect = false };
            if (dialog.ShowDialog() != true) return;

            LoadFileIntoPreview(dialog.FileName);
            AppState.AddStatus("Файл открыт: " + Path.GetFileName(dialog.FileName));

            if (string.IsNullOrWhiteSpace(TableNameBox.Text))
                TableNameBox.Text = Path.GetFileNameWithoutExtension(dialog.FileName).ToLowerInvariant();
        }

        private async void Upload_Click(object sender, RoutedEventArgs e)
        {
            if (_previewTable == null || string.IsNullOrWhiteSpace(TableNameBox.Text)) return;
            var mappings = TypesGrid.ItemsSource as List<ColumnMapping>;
            if (mappings == null || mappings.Count == 0) return;

            Progress.Value = 0;
            StatusText.Text = "Начинаем загрузку...";
            AppState.AddStatus("Запущена загрузка в таблицу " + TableNameBox.Text.Trim());

            await Task.Run(() => UploadData(TableNameBox.Text.Trim(), mappings));
            Progress.Value = 100;
            StatusText.Text = $"✅ Готово. Загружено строк: {_previewTable.Rows.Count}";
            AppState.AddStatus($"Загрузка завершена: {_previewTable.Rows.Count} строк");
        }

        private void UploadData(string tableName, List<ColumnMapping> mappings)
        {
            using (var connection = new NpgsqlConnection(BuildConnectionString()))
            {
                connection.Open();
                using (var create = connection.CreateCommand())
                {
                    create.CommandText = BuildCreateTableSql(tableName, mappings);
                    create.ExecuteNonQuery();
                }

                var columns = string.Join(", ", mappings.Select(m => QuoteIdentifier(m.ColumnName)));
                var parameters = string.Join(", ", mappings.Select((m, i) => "@p" + i));

                using (var transaction = connection.BeginTransaction())
                using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = $"INSERT INTO {BuildTablePath(tableName)} ({columns}) VALUES ({parameters});";
                    for (var i = 0; i < mappings.Count; i++) insert.Parameters.Add(new NpgsqlParameter("@p" + i, DbType.String));

                    for (var rowIndex = 0; rowIndex < _previewTable.Rows.Count; rowIndex++)
                    {
                        var row = _previewTable.Rows[rowIndex];
                        for (var i = 0; i < mappings.Count; i++) insert.Parameters[i].Value = row[mappings[i].ColumnName] ?? DBNull.Value;
                        insert.ExecuteNonQuery();
                        var progress = (rowIndex + 1) * 100.0 / _previewTable.Rows.Count;
                        Dispatcher.Invoke(() => { Progress.Value = progress; StatusText.Text = $"Загружено {rowIndex + 1} из {_previewTable.Rows.Count}"; });
                    }
                    transaction.Commit();
                }
            }
        }

        private string BuildCreateTableSql(string tableName, List<ColumnMapping> mappings)
        {
            var columns = string.Join(", ", mappings.Select(m => $"{QuoteIdentifier(m.ColumnName)} {m.PostgresType}"));
            return $"CREATE TABLE IF NOT EXISTS {BuildTablePath(tableName)} ({columns});";
        }

        private string BuildTablePath(string tableName)
        {
            var profile = ConnectionsCombo.SelectedItem as DbConnectionProfile;
            var schema = profile == null || string.IsNullOrWhiteSpace(profile.Schema) ? "public" : profile.Schema;
            return QuoteIdentifier(schema) + "." + QuoteIdentifier(tableName);
        }

        private static string QuoteIdentifier(string input) => "\"" + input.Replace("\"", "\"\"") + "\"";

        private List<ColumnMapping> BuildColumnMappings(DataTable table) => table.Columns.Cast<DataColumn>().Select(col => new ColumnMapping { ColumnName = col.ColumnName, PostgresType = GuessPostgresType(col) }).ToList();

        private string GuessPostgresType(DataColumn column)
        {
            var values = _previewTable.Rows.Cast<DataRow>().Select(r => r[column.ColumnName]?.ToString()).Where(v => !string.IsNullOrWhiteSpace(v)).Take(30).ToList();
            if (values.Count == 0) return "text";
            if (values.All(v => int.TryParse(v, out _))) return "integer";
            if (values.All(v => long.TryParse(v, out _))) return "bigint";
            if (values.All(v => bool.TryParse(v, out _))) return "boolean";
            if (values.All(v => DateTime.TryParse(v, out _))) return "timestamp";
            if (values.All(v => decimal.TryParse(v, out _))) return "numeric";
            return "text";
        }

        private DataTable LoadXml(string filePath)
        {
            var document = XDocument.Load(filePath);
            var rows = document.Root?.Elements().ToList() ?? new List<XElement>();
            var table = new DataTable();
            var columnNames = rows.SelectMany(r => r.Elements().Select(e => e.Name.LocalName)).Distinct().ToList();
            foreach (var name in columnNames) table.Columns.Add(name, typeof(string));
            foreach (var rowElement in rows)
            {
                var row = table.NewRow();
                foreach (var col in columnNames) row[col] = rowElement.Element(col)?.Value ?? string.Empty;
                table.Rows.Add(row);
            }
            return table;
        }

        private DataTable LoadJson(string filePath)
        {
            var serializer = new JavaScriptSerializer();
            var raw = serializer.DeserializeObject(File.ReadAllText(filePath, Encoding.UTF8)) as object[];
            if (raw == null) throw new InvalidOperationException("Ожидается JSON-массив объектов на верхнем уровне.");
            var rows = raw.Cast<Dictionary<string, object>>().ToList();
            var table = new DataTable();
            var columns = rows.SelectMany(r => r.Keys).Distinct().ToList();
            foreach (var c in columns) table.Columns.Add(c, typeof(string));
            foreach (var item in rows)
            {
                var row = table.NewRow();
                foreach (var c in columns) row[c] = item.ContainsKey(c) && item[c] != null ? item[c].ToString() : string.Empty;
                table.Rows.Add(row);
            }
            return table;
        }

        private string BuildConnectionString()
        {
            var profile = ConnectionsCombo.SelectedItem as DbConnectionProfile;
            if (profile == null) throw new InvalidOperationException("Сначала создайте/выберите подключение к БД.");
            return profile.BuildConnectionString();
        }
    }

    public class ColumnMapping : INotifyPropertyChanged
    {
        private string _postgresType;
        public string ColumnName { get; set; }
        public string PostgresType { get => _postgresType; set { _postgresType = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PostgresType))); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }
}
