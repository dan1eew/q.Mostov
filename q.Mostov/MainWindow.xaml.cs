using System.Windows;

namespace q.Mostov
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void OpenConnectionsWindow_Click(object sender, RoutedEventArgs e)
        {
            new ConnectionsWindow().Show();
        }

        private void OpenImportWindow_Click(object sender, RoutedEventArgs e)
        {
            new ImportWindow().Show();
        }

        private void OpenStatusWindow_Click(object sender, RoutedEventArgs e)
        {
            new StatusWindow().Show();
        }
    }
}
