using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using ProcessExplorerPro.Helpers;
using ProcessExplorerPro.Models;
using ProcessExplorerPro.Services;

namespace ProcessExplorerPro.ViewModels
{
    public class DashboardViewModel : ViewModelBase
    {
        private readonly PerformanceService _performanceService = new();
        private readonly ProcessService _processService = new();
        private readonly DispatcherTimer _timer;
        private int _isUpdating;

        private double _cpuUsage;
        private double _ramUsage;
        private double _gpuUsage;
        private double _diskUsage;
        private double _networkSpeedKbps;
        private double _systemTemp;

        private string _ramDetails = string.Empty;
        private string _diskDetails = string.Empty;
        private string _networkDetails = string.Empty;

        public double CpuUsage { get => _cpuUsage; set => SetProperty(ref _cpuUsage, value); }
        public double RamUsage { get => _ramUsage; set => SetProperty(ref _ramUsage, value); }
        public double GpuUsage { get => _gpuUsage; set => SetProperty(ref _gpuUsage, value); }
        public double DiskUsage { get => _diskUsage; set => SetProperty(ref _diskUsage, value); }
        public double NetworkSpeedKbps { get => _networkSpeedKbps; set => SetProperty(ref _networkSpeedKbps, value); }
        public double SystemTemp { get => _systemTemp; set => SetProperty(ref _systemTemp, value); }
        public string RamDetails { get => _ramDetails; set => SetProperty(ref _ramDetails, value); }
        public string DiskDetails { get => _diskDetails; set => SetProperty(ref _diskDetails, value); }
        public string NetworkDetails { get => _networkDetails; set => SetProperty(ref _networkDetails, value); }

        public ObservableCollection<ProcessItem> TopProcesses { get; } = new();

        public event Action<PerformanceService.SystemMetrics>? MetricsUpdated;

        public DashboardViewModel()
        {
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _timer.Tick += Timer_Tick;
            StartTimer();
        }

        public void StartTimer()
        {
            if (!_timer.IsEnabled)
            {
                _timer.Start();
            }
            UpdateMetricsAsync();
        }

        public void StopTimer()
        {
            _timer.Stop();
        }

        private void Timer_Tick(object? sender, EventArgs e)
        {
            UpdateMetricsAsync();
        }

        private void UpdateMetricsAsync()
        {
            if (Interlocked.CompareExchange(ref _isUpdating, 1, 0) != 0)
                return;

            Task.Run(() =>
            {
                try
                {
                    var metrics = _performanceService.GetSystemMetrics();
                    var topCpu = _processService.GetTopProcesses(5);

                    var app = Application.Current;
                    if (app == null) return;

                    app.Dispatcher.BeginInvoke(() =>
                    {
                        CpuUsage = metrics.CpuUsage;
                        RamUsage = metrics.RamUsage;
                        GpuUsage = metrics.GpuUsage;
                        DiskUsage = metrics.DiskUsage;
                        NetworkSpeedKbps = metrics.NetworkSpeedKbps;
                        SystemTemp = metrics.SystemTemp;

                        RamDetails = $"{metrics.RamUsedGb:F1} GB / {metrics.RamTotalGb:F1} GB";
                        DiskDetails = $"{metrics.DiskSpeedMbps:F1} MB/s";
                        NetworkDetails = metrics.NetworkSpeedKbps > 1024
                            ? $"{metrics.NetworkSpeedKbps / 1024.0:F2} Mbps"
                            : $"{metrics.NetworkSpeedKbps:F1} Kbps";

                        MetricsUpdated?.Invoke(metrics);

                        // Update TopProcesses smoothly in-place to avoid UI flicker
                        for (int i = 0; i < topCpu.Count; i++)
                        {
                            var src = topCpu[i];
                            if (i < TopProcesses.Count)
                            {
                                var dst = TopProcesses[i];
                                dst.Name = src.Name;
                                dst.Pid = src.Pid;
                                dst.CpuPercent = src.CpuPercent;
                                dst.MemoryBytes = src.MemoryBytes;
                                dst.Path = src.Path;
                                dst.User = src.User;
                            }
                            else
                            {
                                TopProcesses.Add(src);
                            }
                        }

                        while (TopProcesses.Count > topCpu.Count)
                        {
                            TopProcesses.RemoveAt(TopProcesses.Count - 1);
                        }
                    }, DispatcherPriority.Normal);
                }
                catch
                {
                    // Gracefully handle query interruptions
                }
                finally
                {
                    Interlocked.Exchange(ref _isUpdating, 0);
                }
            });
        }
    }
}
