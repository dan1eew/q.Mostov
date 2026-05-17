using System.Windows;

namespace q.Mostov
{
    public partial class StatusWindow : Window
    {
        public StatusWindow()
        {
            InitializeComponent();
            AppState.StatusChanged += OnStatusChanged;
        }

        private void OnStatusChanged(string message)
        {
            Dispatcher.Invoke(() => LogList.Items.Insert(0, message));
        }

        protected override void OnClosed(System.EventArgs e)
        {
            AppState.StatusChanged -= OnStatusChanged;
            base.OnClosed(e);
        }
    }
}
