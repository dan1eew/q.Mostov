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
    public partial class MainWindow : Window
    {
        private DataTable _previewTable;

        public static readonly List<string> PostgresTypes = new List<string>
        {
            "text", "integer", "bigint", "numeric", "boolean", "timestamp", "date", "double precision"
        };

        public MainWindow()
        {
            InitializeComponent();
        }

        private async void TestConnectionButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using (var connection = new NpgsqlConnection(BuildConnectionString()))
                {
                    await connection.OpenAsync();
                    ConnectionStatusText.Text = "✅ Подключение успешно.";
                }
            }
            catch (Exception ex)
            {
                ConnectionStatusText.Text = "❌ Ошибка подключения: " + ex.Message;
            }
        }

        private void OpenFileButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "Data files|*.xml;*.json|XML|*.xml|JSON|*.json",
                Multiselect = false
            };

            if (dialog.ShowDialog() != true) return;

            try
            {
                var extension = Path.GetExtension(dialog.FileName)?.ToLowerInvariant();
                _previewTable = extension == ".xml" ? LoadXml(dialog.FileName) : LoadJson(dialog.FileName);

                if (_previewTable.Rows.Count == 0)
                {
                    MessageBox.Show("Файл загружен, но не содержит строк данных.", "Инфо", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                PreviewDataGrid.ItemsSource = _previewTable.DefaultView;
                ColumnsDataGrid.ItemsSource = BuildColumnMappings(_previewTable);
                FileInfoText.Text = $"{Path.GetFileName(dialog.FileName)} | строк: {_previewTable.Rows.Count}, колонок: {_previewTable.Columns.Count}";

                if (string.IsNullOrWhiteSpace(TableNameTextBox.Text))
                {
                    TableNameTextBox.Text = Path.GetFileNameWithoutExtension(dialog.FileName).ToLowerInvariant();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка чтения файла: " + ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void UploadButton_Click(object sender, RoutedEventArgs e)
        {
            if (_previewTable == null)
            {
                MessageBox.Show("Сначала загрузите XML или JSON файл.", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(TableNameTextBox.Text))
            {
                MessageBox.Show("Введите имя таблицы.", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var mappings = ColumnsDataGrid.ItemsSource as List<ColumnMapping>;
            if (mappings == null || mappings.Count == 0)
            {
                MessageBox.Show("Не удалось получить настройки колонок.", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            UploadProgressBar.Value = 0;
            UploadStatusText.Text = "Начинаем загрузку...";

            try
            {
                await Task.Run(() => UploadData(TableNameTextBox.Text.Trim(), mappings));
                UploadProgressBar.Value = 100;
                UploadStatusText.Text = $"✅ Готово. Загружено строк: {_previewTable.Rows.Count}";
            }
            catch (Exception ex)
            {
                UploadStatusText.Text = "❌ Ошибка загрузки: " + ex.Message;
            }
        }

        private void UploadData(string tableName, List<ColumnMapping> mappings)
        {
            using (var connection = new NpgsqlConnection(BuildConnectionString()))
            {
                connection.Open();

                var mode = Dispatcher.Invoke(() => ModeComboBox.SelectedIndex);
                if (mode == 0)
                {
                    using (var create = connection.CreateCommand())
                    {
                        create.CommandText = BuildCreateTableSql(tableName, mappings);
                        create.ExecuteNonQuery();
                    }
                }

                var columns = string.Join(", ", mappings.Select(m => QuoteIdentifier(m.ColumnName)));
                var parameters = string.Join(", ", mappings.Select((m, i) => "@p" + i));

                using (var transaction = connection.BeginTransaction())
                using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = $"INSERT INTO {BuildTablePath(tableName)} ({columns}) VALUES ({parameters});";

                    for (var i = 0; i < mappings.Count; i++)
                    {
                        insert.Parameters.Add(new NpgsqlParameter("@p" + i, DbType.String));
                    }

                    for (var rowIndex = 0; rowIndex < _previewTable.Rows.Count; rowIndex++)
                    {
                        var row = _previewTable.Rows[rowIndex];
                        for (var i = 0; i < mappings.Count; i++)
                        {
                            insert.Parameters[i].Value = row[mappings[i].ColumnName] ?? DBNull.Value;
                        }

                        insert.ExecuteNonQuery();
                        var progress = (rowIndex + 1) * 100.0 / _previewTable.Rows.Count;
                        Dispatcher.Invoke(() =>
                        {
                            UploadProgressBar.Value = progress;
                            UploadStatusText.Text = $"Загружено {rowIndex + 1} из {_previewTable.Rows.Count}";
                        });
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
            var schema = string.IsNullOrWhiteSpace(SchemaTextBox.Text) ? "public" : SchemaTextBox.Text.Trim();
            return QuoteIdentifier(schema) + "." + QuoteIdentifier(tableName);
        }

        private static string QuoteIdentifier(string input)
        {
            return "\"" + input.Replace("\"", "\"\"") + "\"";
        }

        private List<ColumnMapping> BuildColumnMappings(DataTable table)
        {
            return table.Columns.Cast<DataColumn>()
                .Select(col => new ColumnMapping
                {
                    ColumnName = col.ColumnName,
                    PostgresType = GuessPostgresType(col)
                })
                .ToList();
        }

        private string GuessPostgresType(DataColumn column)
        {
            var values = _previewTable.Rows.Cast<DataRow>()
                .Select(r => r[column.ColumnName]?.ToString())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Take(30)
                .ToList();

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
                foreach (var col in columnNames)
                {
                    var element = rowElement.Element(col);
                    row[col] = element?.Value ?? string.Empty;
                }
                table.Rows.Add(row);
            }

            return table;
        }

        private DataTable LoadJson(string filePath)
        {
            var serializer = new JavaScriptSerializer();
            var content = File.ReadAllText(filePath, Encoding.UTF8);
            var raw = serializer.DeserializeObject(content) as object[];

            if (raw == null)
                throw new InvalidOperationException("Ожидается JSON-массив объектов на верхнем уровне.");

            var rows = raw.Cast<Dictionary<string, object>>().ToList();
            var table = new DataTable();

            var columns = rows.SelectMany(r => r.Keys).Distinct().ToList();
            foreach (var c in columns) table.Columns.Add(c, typeof(string));

            foreach (var item in rows)
            {
                var row = table.NewRow();
                foreach (var c in columns)
                {
                    row[c] = item.ContainsKey(c) && item[c] != null ? item[c].ToString() : string.Empty;
                }
                table.Rows.Add(row);
            }

            return table;
        }

        private string BuildConnectionString()
        {
            return $"Host={HostTextBox.Text.Trim()};Port={PortTextBox.Text.Trim()};Database={DatabaseTextBox.Text.Trim()};Username={UserTextBox.Text.Trim()};Password={PasswordBox.Password};";
        }
    }

    public class ColumnMapping : INotifyPropertyChanged
    {
        private string _postgresType;

        public string ColumnName { get; set; }

        public string PostgresType
        {
            get => _postgresType;
            set
            {
                _postgresType = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PostgresType)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
