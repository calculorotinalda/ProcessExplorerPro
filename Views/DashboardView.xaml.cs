using System.Windows;
using System.Windows.Controls;
using ProcessExplorerPro.ViewModels;

namespace ProcessExplorerPro.Views
{
    public partial class DashboardView : UserControl
    {
        private readonly DashboardViewModel _viewModel;

        public DashboardView()
        {
            InitializeComponent();
            _viewModel = new DashboardViewModel();
            DataContext = _viewModel;

            Loaded += DashboardView_Loaded;
            Unloaded += DashboardView_Unloaded;
        }

        private void DashboardView_Loaded(object sender, RoutedEventArgs e)
        {
            _viewModel.MetricsUpdated -= ViewModel_MetricsUpdated;
            _viewModel.MetricsUpdated += ViewModel_MetricsUpdated;
            _viewModel.StartTimer();
        }

        private void ViewModel_MetricsUpdated(Services.PerformanceService.SystemMetrics metrics)
        {
            CpuChart.AddValue(metrics.CpuUsage);
            RamChart.AddValue(metrics.RamUsage);
            GpuChart.AddValue(metrics.GpuUsage);
            DiskChart.AddValue(metrics.DiskUsage);
            NetworkChart.AddValue(metrics.NetworkSpeedKbps);
            TempChart.AddValue(metrics.SystemTemp);
        }

        private void DashboardView_Unloaded(object sender, RoutedEventArgs e)
        {
            _viewModel.StopTimer();
            _viewModel.MetricsUpdated -= ViewModel_MetricsUpdated;
        }
    }
}
