using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ProcessExplorerPro.Helpers;
using ProcessExplorerPro.Models;
using ProcessExplorerPro.Services;

namespace ProcessExplorerPro.ViewModels
{
    public class ProcessesViewModel : ViewModelBase
    {
        private readonly ProcessService _processService = new();
        private readonly AiService _aiService = new();
        private readonly DispatcherTimer _timer;
        private readonly HashSet<int> _collapsedPids = new();
        private int _isRefreshing;
        private int _lastLoadedDetailPid = -1;

        private string _searchText = string.Empty;
        private string _selectedViewMode = "Tree"; // "Tree" or "Flat"
        private string _selectedGroupMode = "None"; // "None", "User", "Category"
        private ProcessItem? _selectedProcess;

        // Details Panel Properties
        private string _detailPublisher = string.Empty;
        private string _detailVersion = string.Empty;
        private string _detailDate = string.Empty;
        private string _detailCommandLine = string.Empty;
        private string _detailIntegrity = string.Empty;
        private string _detailRiskLevel = "Low";
        private int _detailRiskScore;
        private string _detailAiExplanation = string.Empty;
        private string _detailVirusTotal = string.Empty;

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                {
                    ApplyFilterAndSort();
                }
            }
        }

        public string SelectedViewMode
        {
            get => _selectedViewMode;
            set
            {
                if (SetProperty(ref _selectedViewMode, value))
                {
                    ApplyFilterAndSort();
                }
            }
        }

        public string SelectedGroupMode
        {
            get => _selectedGroupMode;
            set
            {
                if (SetProperty(ref _selectedGroupMode, value))
                {
                    ApplyFilterAndSort();
                }
            }
        }

        public ProcessItem? SelectedProcess
        {
            get => _selectedProcess;
            set
            {
                if (SetProperty(ref _selectedProcess, value))
                {
                    int newPid = value?.Pid ?? -1;
                    if (newPid != _lastLoadedDetailPid)
                    {
                        _lastLoadedDetailPid = newPid;
                        LoadProcessDetailsAsync(value);
                    }
                }
            }
        }

        // Selected process details binding properties
        public string DetailPublisher { get => _detailPublisher; set => SetProperty(ref _detailPublisher, value); }
        public string DetailVersion { get => _detailVersion; set => SetProperty(ref _detailVersion, value); }
        public string DetailDate { get => _detailDate; set => SetProperty(ref _detailDate, value); }
        public string DetailCommandLine { get => _detailCommandLine; set => SetProperty(ref _detailCommandLine, value); }
        public string DetailIntegrity { get => _detailIntegrity; set => SetProperty(ref _detailIntegrity, value); }
        public string DetailRiskLevel { get => _detailRiskLevel; set => SetProperty(ref _detailRiskLevel, value); }
        public int DetailRiskScore { get => _detailRiskScore; set => SetProperty(ref _detailRiskScore, value); }
        public string DetailAiExplanation { get => _detailAiExplanation; set => SetProperty(ref _detailAiExplanation, value); }
        public string DetailVirusTotal { get => _detailVirusTotal; set => SetProperty(ref _detailVirusTotal, value); }

        public ObservableCollection<ProcessItem> DisplayedProcesses { get; } = new();
        public ObservableCollection<string> LoadedModules { get; } = new();
        public ObservableCollection<ProcessThreadInfo> ProcessThreads { get; } = new();

        public ICommand KillCommand { get; }
        public ICommand ChangePriorityCommand { get; }
        public ICommand ExportCommand { get; }
        public ICommand ToggleExpandCommand { get; }

        private List<ProcessItem> _cachedFlat = new();
        private List<ProcessItem> _cachedTree = new();

        public event Action<ProcessItem>? SelectedProcessMetricsUpdated;

        public ProcessesViewModel()
        {
            KillCommand = new RelayCommand(ExecuteKill, CanKillProcess);
            ChangePriorityCommand = new RelayCommand(ExecuteChangePriority, CanInteractWithProcess);
            ExportCommand = new RelayCommand(ExecuteExport);
            ToggleExpandCommand = new RelayCommand(ExecuteToggleExpand);

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1.5)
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
            RefreshListAsync();
        }

        public void StopTimer()
        {
            _timer.Stop();
        }

        private void Timer_Tick(object? sender, EventArgs e)
        {
            RefreshListAsync();
        }

        private void RefreshListAsync()
        {
            if (Interlocked.CompareExchange(ref _isRefreshing, 1, 0) != 0)
                return;

            Task.Run(() =>
            {
                try
                {
                    var result = _processService.GetProcesses();

                    var app = Application.Current;
                    if (app == null) return;

                    app.Dispatcher.BeginInvoke(() =>
                    {
                        // Restore collapsed tree state
                        if (_collapsedPids.Count > 0)
                        {
                            foreach (var p in result.FlatList)
                            {
                                if (_collapsedPids.Contains(p.Pid))
                                    p.IsExpanded = false;
                            }
                        }

                        _cachedFlat = result.FlatList;
                        _cachedTree = result.TreeList;

                        ApplyFilterAndSort();

                        // Keep detail panel charts updated for selected process
                        if (SelectedProcess != null)
                        {
                            var updatedSelected = _cachedFlat.FirstOrDefault(p => p.Pid == SelectedProcess.Pid);
                            if (updatedSelected != null)
                            {
                                SelectedProcessMetricsUpdated?.Invoke(updatedSelected);
                            }
                        }
                    }, DispatcherPriority.Normal);
                }
                catch
                {
                    // ignore transient enumeration errors
                }
                finally
                {
                    Interlocked.Exchange(ref _isRefreshing, 0);
                }
            });
        }

        private void ApplyFilterAndSort()
        {
            int? selectedPid = SelectedProcess?.Pid;
            var filtered = new List<ProcessItem>(_cachedFlat.Count);

            if (SelectedViewMode == "Tree" && string.IsNullOrEmpty(SearchText))
            {
                foreach (var root in _cachedTree)
                {
                    AddTreeItemToFlatList(root, filtered);
                }
            }
            else
            {
                IEnumerable<ProcessItem> query = _cachedFlat;
                if (!string.IsNullOrEmpty(SearchText))
                {
                    string search = SearchText.Trim();
                    query = query.Where(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                             p.TaskOrExecutable.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                             p.Path.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                             p.Pid.ToString().Contains(search));
                }

                filtered = SelectedGroupMode switch
                {
                    "User" => query.OrderBy(p => p.User).ThenBy(p => p.Name).ToList(),
                    "Category" => query.OrderBy(p => p.Description).ThenBy(p => p.Name).ToList(),
                    _ => query.OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.MemoryBytes).ToList()
                };

                foreach (var item in filtered)
                {
                    item.Depth = 0;
                }
            }

            // Update existing ObservableCollection in-place to prevent DataGrid jump / selection flicker
            var existingByPid = new Dictionary<int, ProcessItem>(DisplayedProcesses.Count);
            foreach (var item in DisplayedProcesses)
            {
                existingByPid[item.Pid] = item;
            }

            var targetPids = new HashSet<int>(filtered.Select(p => p.Pid));

            // Remove items that no longer exist
            for (int i = DisplayedProcesses.Count - 1; i >= 0; i--)
            {
                if (!targetPids.Contains(DisplayedProcesses[i].Pid))
                {
                    DisplayedProcesses.RemoveAt(i);
                }
            }

            // Insert / reorder / update in-place
            for (int i = 0; i < filtered.Count; i++)
            {
                var fresh = filtered[i];
                if (existingByPid.TryGetValue(fresh.Pid, out var existing))
                {
                    // Update dynamic properties in-place so WPF bindings refresh smoothly without recreating rows
                    existing.CpuPercent = fresh.CpuPercent;
                    existing.MemoryBytes = fresh.MemoryBytes;
                    existing.GpuPercent = fresh.GpuPercent;
                    existing.DiskBytesPerSec = fresh.DiskBytesPerSec;
                    existing.ThreadsCount = fresh.ThreadsCount;
                    existing.HandlesCount = fresh.HandlesCount;
                    existing.Priority = fresh.Priority;
                    existing.Status = fresh.Status;
                    existing.ExecutableName = fresh.ExecutableName;
                    existing.TaskOrExecutable = fresh.TaskOrExecutable;
                    existing.Depth = fresh.Depth;
                    existing.IsExpanded = fresh.IsExpanded;

                    // Sync children count for tree chevron visibility
                    if (existing.Children.Count != fresh.Children.Count)
                    {
                        existing.Children.Clear();
                        foreach (var c in fresh.Children) existing.Children.Add(c);
                    }

                    int currentIndex = DisplayedProcesses.IndexOf(existing);
                    if (currentIndex != i && currentIndex >= 0)
                    {
                        DisplayedProcesses.Move(currentIndex, i);
                    }
                }
                else
                {
                    DisplayedProcesses.Insert(i, fresh);
                }
            }

            // Restore selection reference cleanly if needed
            if (selectedPid.HasValue && (SelectedProcess == null || SelectedProcess.Pid != selectedPid.Value))
            {
                var match = DisplayedProcesses.FirstOrDefault(p => p.Pid == selectedPid.Value);
                if (match != null)
                {
                    _selectedProcess = match;
                    OnPropertyChanged(nameof(SelectedProcess));
                }
            }
        }

        private void AddTreeItemToFlatList(ProcessItem item, List<ProcessItem> list)
        {
            list.Add(item);
            if (item.IsExpanded && item.Children.Count > 0)
            {
                foreach (var child in item.Children)
                {
                    AddTreeItemToFlatList(child, list);
                }
            }
        }

        private void ExecuteToggleExpand(object? obj)
        {
            if (obj is ProcessItem item)
            {
                bool newState = !item.IsExpanded;
                item.IsExpanded = newState;

                if (newState)
                    _collapsedPids.Remove(item.Pid);
                else
                    _collapsedPids.Add(item.Pid);

                // Sync cached tree item too
                var cached = _cachedFlat.FirstOrDefault(p => p.Pid == item.Pid);
                if (cached != null) cached.IsExpanded = newState;

                ApplyFilterAndSort();
            }
        }

        private bool CanKillProcess(object? obj)
        {
            var target = obj as ProcessItem ?? SelectedProcess;
            return target != null && target.Pid > 4;
        }

        private bool CanInteractWithProcess(object? obj)
        {
            return SelectedProcess != null && SelectedProcess.Pid > 4;
        }

        private void ExecuteKill(object? obj)
        {
            var target = obj as ProcessItem ?? SelectedProcess;
            if (target == null || target.Pid <= 4) return;

            var result = MessageBox.Show(
                $"Tem a certeza de que deseja terminar o processo {target.Name} (PID: {target.Pid})?",
                "Terminar Processo - Process Explorer Pro",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes) return;

            int pidToKill = target.Pid;
            string procName = target.Name;

            Task.Run(() =>
            {
                try
                {
                    using var proc = Process.GetProcessById(pidToKill);
                    proc.Kill(true);

                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        if (SelectedProcess?.Pid == pidToKill)
                        {
                            SelectedProcess = null;
                        }
                        RefreshListAsync();
                    });
                }
                catch (Exception ex)
                {
                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        MessageBox.Show(
                            $"Erro ao terminar o processo {procName} (PID: {pidToKill}):\n{ex.Message}",
                            "Erro",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                    });
                }
            });
        }

        private void ExecuteChangePriority(object? obj)
        {
            if (SelectedProcess == null || obj is not string priorityStr) return;

            try
            {
                using var proc = Process.GetProcessById(SelectedProcess.Pid);
                ProcessPriorityClass priorityClass = priorityStr switch
                {
                    "RealTime" => ProcessPriorityClass.RealTime,
                    "High" => ProcessPriorityClass.High,
                    "AboveNormal" => ProcessPriorityClass.AboveNormal,
                    "BelowNormal" => ProcessPriorityClass.BelowNormal,
                    "Idle" => ProcessPriorityClass.Idle,
                    _ => ProcessPriorityClass.Normal
                };

                proc.PriorityClass = priorityClass;
                SelectedProcess.Priority = priorityStr;
                MessageBox.Show($"Prioridade alterada para {priorityStr}.", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Erro ao alterar prioridade: {ex.Message}\nNota: Alterar para RealTime ou gerir processos do sistema requer privilégios elevados.", "Acesso Negado", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExecuteExport(object? obj)
        {
            if (obj is not string format) return;

            var sfd = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Exportar Relatório - Process Explorer Pro",
                FileName = $"ProcessExplorerPro_Export_{DateTime.Now:yyyyMMdd_HHmmss}"
            };

            if (format == "CSV")
            {
                sfd.Filter = "CSV Files (*.csv)|*.csv";
                if (sfd.ShowDialog() == true)
                {
                    ExportService.ExportToCsv(_cachedFlat, sfd.FileName);
                    MessageBox.Show("Dados exportados para CSV com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            else if (format == "JSON")
            {
                sfd.Filter = "JSON Files (*.json)|*.json";
                if (sfd.ShowDialog() == true)
                {
                    ExportService.ExportToJson(_cachedFlat, sfd.FileName);
                    MessageBox.Show("Dados exportados para JSON com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            else if (format == "HTML")
            {
                sfd.Filter = "HTML Files (*.html)|*.html";
                if (sfd.ShowDialog() == true)
                {
                    ExportService.ExportToHtml(_cachedFlat, sfd.FileName);
                    MessageBox.Show("Relatório HTML gerado com sucesso!", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
        }

        private void LoadProcessDetailsAsync(ProcessItem? process)
        {
            LoadedModules.Clear();
            ProcessThreads.Clear();

            if (process == null)
            {
                DetailPublisher = string.Empty;
                DetailVersion = string.Empty;
                DetailDate = string.Empty;
                DetailCommandLine = string.Empty;
                DetailIntegrity = string.Empty;
                DetailRiskLevel = "Low";
                DetailRiskScore = 0;
                DetailAiExplanation = string.Empty;
                DetailVirusTotal = string.Empty;
                return;
            }

            // Populate immediately available fields without blocking UI
            DetailPublisher = process.Publisher;
            DetailIntegrity = process.IntegrityLevel;
            DetailVersion = "A carregar...";
            DetailDate = "A carregar...";
            DetailCommandLine = "A carregar...";

            var aiReport = _aiService.AnalyzeProcess(process.Name, process.Path, !process.Publisher.Equals("Unknown"), process.Publisher);
            DetailRiskScore = aiReport.RiskScore;
            DetailRiskLevel = aiReport.RiskScore >= 75 ? "Perigo" : (aiReport.RiskScore >= 40 ? "Alerta" : "Seguro");

            var findingsSb = new System.Text.StringBuilder();
            findingsSb.AppendLine(aiReport.Description);
            findingsSb.AppendLine("\n**Análise de Segurança:**");
            foreach (var finding in aiReport.Findings) findingsSb.AppendLine($"- {finding}");
            findingsSb.AppendLine("\n**Recomendações:**");
            foreach (var suggestion in aiReport.Suggestions) findingsSb.AppendLine($"- {suggestion}");
            DetailAiExplanation = findingsSb.ToString();
            DetailVirusTotal = $"{aiReport.VirusTotalStatus} ({aiReport.VirusTotalPositives}/{aiReport.VirusTotalTotal})";

            int targetPid = process.Pid;
            string targetPath = process.Path;

            // Load heavy details (FileVersion, WMI CommandLine, DLL modules, Threads) asynchronously
            Task.Run(() =>
            {
                string version = "N/A";
                string dateStr = "Unknown";
                string cmdLine = "N/A";

                if (!string.IsNullOrEmpty(targetPath) && targetPath != "System Process" && File.Exists(targetPath))
                {
                    try
                    {
                        var fvi = FileVersionInfo.GetVersionInfo(targetPath);
                        version = fvi.ProductVersion ?? fvi.FileVersion ?? "N/A";
                        dateStr = File.GetCreationTime(targetPath).ToString("yyyy-MM-dd HH:mm:ss");
                    }
                    catch { }
                }

                try
                {
                    using var searcher = new ManagementObjectSearcher(
                        $"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {targetPid}");
                    using var collection = searcher.Get();
                    foreach (ManagementObject obj in collection)
                    {
                        cmdLine = obj["CommandLine"]?.ToString() ?? "N/A";
                    }
                }
                catch { }

                var modules = ProcessHelper.GetLoadedModules(targetPid);
                var threads = ProcessHelper.GetProcessThreads(targetPid);

                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (SelectedProcess?.Pid != targetPid) return;

                    DetailVersion = version;
                    DetailDate = dateStr;
                    DetailCommandLine = cmdLine;

                    LoadedModules.Clear();
                    foreach (var mod in modules) LoadedModules.Add(mod);

                    ProcessThreads.Clear();
                    foreach (var t in threads) ProcessThreads.Add(t);
                });
            });
        }
    }
}
