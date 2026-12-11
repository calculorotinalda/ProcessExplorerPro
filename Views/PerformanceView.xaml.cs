using System.Windows;
using System.Windows.Controls;
using ProcessExplorerPro.ViewModels;

namespace ProcessExplorerPro.Views
{
    public partial class PerformanceView : UserControl
    {
        private readonly PerformanceViewModel _viewModel;

        public PerformanceView()
        {
            InitializeComponent();
            _viewModel = new PerformanceViewModel();
            DataContext = _viewModel;

            Loaded += PerformanceView_Loaded;
            Unloaded += PerformanceView_Unloaded;
        }

        private void PerformanceView_Loaded(object sender, RoutedEventArgs e)
        {
            _viewModel.PerformanceMetricsUpdated -= ViewModel_PerformanceMetricsUpdated;
            _viewModel.PerformanceMetricsUpdated += ViewModel_PerformanceMetricsUpdated;
            _viewModel.StartTimer();
        }

        private void ViewModel_PerformanceMetricsUpdated(Services.PerformanceService.SystemMetrics metrics)
        {
            MiniCpuChart.AddValue(metrics.CpuUsage);
            MiniRamChart.AddValue(metrics.RamUsage);
            MiniGpuChart.AddValue(metrics.GpuUsage);
            MiniDiskChart.AddValue(metrics.DiskUsage);
            MiniNetworkChart.AddValue(metrics.NetworkSpeedKbps);

            DetailedCpuChart.AddValue(metrics.CpuUsage);
            DetailedRamChart.AddValue(metrics.RamUsage);
            DetailedGpuChart.AddValue(metrics.GpuUsage);

            if (metrics.DiskUsage > DetailedDiskChart.MaxValue)
            {
                DetailedDiskChart.MaxValue = Math.Max(100.0, metrics.DiskUsage * 1.3);
            }
            DetailedDiskChart.AddValue(metrics.DiskUsage);

            if (metrics.NetworkSpeedKbps > DetailedNetworkChart.MaxValue)
            {
                DetailedNetworkChart.MaxValue = Math.Max(1000.0, metrics.NetworkSpeedKbps * 1.3);
            }
            DetailedNetworkChart.AddValue(metrics.NetworkSpeedKbps);
        }

        private void PerformanceView_Unloaded(object sender, RoutedEventArgs e)
        {
            _viewModel.StopTimer();
            _viewModel.PerformanceMetricsUpdated -= ViewModel_PerformanceMetricsUpdated;
        }
    }
}
