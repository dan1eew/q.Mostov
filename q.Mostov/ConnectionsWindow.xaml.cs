using Npgsql;
using System;
using System.Windows;

namespace q.Mostov
{
    public partial class ConnectionsWindow : Window
    {
        public ConnectionsWindow()
        {
            InitializeComponent();
            RefreshGrid();
            NameBox.Text = "Основная БД";
        }

        private async void Test_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var profile = BuildProfile();
                using (var conn = new NpgsqlConnection(profile.BuildConnectionString()))
                {
                    await conn.OpenAsync();
                }
                StateText.Text = "✅ Подключение успешно";
                AppState.AddStatus($"Проверка подключения '{profile.Name}': успешно");
            }
            catch (Exception ex)
            {
                StateText.Text = "❌ " + ex.Message;
                AppState.AddStatus($"Проверка подключения: ошибка {ex.Message}");
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var profile = BuildProfile();
            AppState.Profiles.Add(profile);
            RefreshGrid();
            StateText.Text = "✅ Подключение сохранено";
            AppState.AddStatus($"Сохранено подключение '{profile.Name}'");
        }

        private DbConnectionProfile BuildProfile() => new DbConnectionProfile
        {
            Name = NameBox.Text.Trim(), Host = HostBox.Text.Trim(), Port = PortBox.Text.Trim(),
            Database = DbBox.Text.Trim(), User = UserBox.Text.Trim(), Password = PassBox.Password,
            Schema = string.IsNullOrWhiteSpace(SchemaBox.Text) ? "public" : SchemaBox.Text.Trim()
        };

        private void RefreshGrid()
        {
            ProfilesGrid.ItemsSource = null;
            ProfilesGrid.ItemsSource = AppState.Profiles;
        }
    }
}
