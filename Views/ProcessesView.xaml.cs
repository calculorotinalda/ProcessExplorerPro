using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProcessExplorerPro.Models;
using ProcessExplorerPro.ViewModels;

namespace ProcessExplorerPro.Views
{
    public partial class ProcessesView : UserControl
    {
        private readonly ProcessesViewModel _viewModel;

        public ProcessesView()
        {
            InitializeComponent();
            _viewModel = new ProcessesViewModel();
            DataContext = _viewModel;

            Loaded += ProcessesView_Loaded;
            Unloaded += ProcessesView_Unloaded;
        }

        private void ProcessesView_Loaded(object sender, RoutedEventArgs e)
        {
            _viewModel.SelectedProcessMetricsUpdated -= ViewModel_SelectedProcessMetricsUpdated;
            _viewModel.SelectedProcessMetricsUpdated += ViewModel_SelectedProcessMetricsUpdated;
            _viewModel.StartTimer();
        }

        private void ViewModel_SelectedProcessMetricsUpdated(ProcessItem updatedProcess)
        {
            if (_viewModel.SelectedProcess == null || _viewModel.SelectedProcess.Pid != updatedProcess.Pid) return;

            ProcessCpuChart.AddValue(updatedProcess.CpuPercent);

            double memMb = updatedProcess.MemoryBytes / (1024.0 * 1024.0);
            if (memMb > ProcessRamChart.MaxValue)
            {
                ProcessRamChart.MaxValue = Math.Max(128.0, memMb * 1.3);
            }
            ProcessRamChart.AddValue(memMb);

            double diskKb = updatedProcess.DiskBytesPerSec / 1024.0;
            if (diskKb > ProcessDiskChart.MaxValue)
            {
                ProcessDiskChart.MaxValue = Math.Max(500.0, diskKb * 1.3);
            }
            ProcessDiskChart.AddValue(diskKb);
        }

        private void DataGridRow_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is DataGridRow row)
            {
                row.IsSelected = true;
                if (row.Item is ProcessItem item)
                {
                    _viewModel.SelectedProcess = item;
                }
            }
        }

        private void CloseDetails_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.SelectedProcess = null;
        }

        private void ProcessesView_Unloaded(object sender, RoutedEventArgs e)
        {
            _viewModel.StopTimer();
            _viewModel.SelectedProcessMetricsUpdated -= ViewModel_SelectedProcessMetricsUpdated;
        }
    }
}
