using System.Collections.ObjectModel;
using System.Management;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ProcessExplorerPro.Helpers;
using ProcessExplorerPro.Models;

namespace ProcessExplorerPro.ViewModels
{
    public class ServicesViewModel : ViewModelBase
    {
        private readonly DispatcherTimer _timer;
        private int _isLoading;
        private string _searchText = string.Empty;
        private ServiceItem? _selectedService;
        private string _selectedStartupType = "Manual";
        private bool _isBusy;

        public string[] StartupTypeOptions { get; } =
        {
            "Automático",
            "Automático (Atrasado)",
            "Manual",
            "Desativado"
        };

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (SetProperty(ref _searchText, value))
                {
                    ApplyFilter();
                }
            }
        }

        public ServiceItem? SelectedService
        {
            get => _selectedService;
            set
            {
                if (SetProperty(ref _selectedService, value))
                {
                    if (value != null)
                    {
                        SelectedStartupType = NormalizeStartTypeDisplay(value.StartType);
                    }
                    CommandManager.InvalidateRequerySuggested();
                }
            }
        }

        public string SelectedStartupType
        {
            get => _selectedStartupType;
            set => SetProperty(ref _selectedStartupType, value);
        }

        public bool IsBusy
        {
            get => _isBusy;
            set => SetProperty(ref _isBusy, value);
        }

        public ObservableCollection<ServiceItem> DisplayedServices { get; } = new();

        public ICommand StartCommand { get; }
        public ICommand StopCommand { get; }
        public ICommand RestartCommand { get; }
        public ICommand ChangeStartTypeCommand { get; }
        public ICommand RefreshCommand { get; }

        private List<ServiceItem> _allServices = new();

        public ServicesViewModel()
        {
            StartCommand = new RelayCommand(ExecuteStart, CanStartService);
            StopCommand = new RelayCommand(ExecuteStop, CanStopService);
            RestartCommand = new RelayCommand(ExecuteRestart, CanInteractWithService);
            ChangeStartTypeCommand = new RelayCommand(ExecuteChangeStartType, CanInteractWithService);
            RefreshCommand = new RelayCommand(_ => LoadServicesAsync());

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _timer.Tick += (_, _) => LoadServicesAsync();
            StartTimer();
        }

        public void StartTimer()
        {
            if (!_timer.IsEnabled)
            {
                _timer.Start();
            }
            LoadServicesAsync();
        }

        public void StopTimer()
        {
            _timer.Stop();
        }

        private void LoadServicesAsync()
        {
            if (Interlocked.CompareExchange(ref _isLoading, 1, 0) != 0)
                return;

            Task.Run(() =>
            {
                try
                {
                    // Native SCM + Registry enumeration (~15-30 ms vs 2000ms WMI!)
                    var list = WinApi.GetAllServicesFast();

                    // Fallback to WMI only if SCM failed
                    if (list.Count == 0)
                    {
                        using var searcher = new ManagementObjectSearcher(
                            "SELECT Name, DisplayName, ProcessId, State, StartMode, StartName, Description FROM Win32_Service");
                        using var collection = searcher.Get();
                        foreach (ManagementObject obj in collection)
                        {
                            list.Add(new ServiceItem
                            {
                                Name = obj["Name"]?.ToString() ?? string.Empty,
                                DisplayName = obj["DisplayName"]?.ToString() ?? string.Empty,
                                Pid = Convert.ToInt32(obj["ProcessId"] ?? 0),
                                Status = obj["State"]?.ToString() ?? "Stopped",
                                StartType = obj["StartMode"]?.ToString() ?? "Manual",
                                LogOnAs = obj["StartName"]?.ToString() ?? "LocalSystem",
                                Description = obj["Description"]?.ToString() ?? "N/A"
                            });
                        }
                    }

                    // Normalize StartType labels to clean Portuguese for UI consistency
                    foreach (var svc in list)
                    {
                        svc.StartType = NormalizeStartTypeDisplay(svc.StartType);
                    }

                    var sorted = list.OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();

                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        _allServices = sorted;
                        ApplyFilter();
                    }, DispatcherPriority.Normal);
                }
                catch (Exception ex)
                {
                    Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        MessageBox.Show($"Erro ao carregar serviços: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    });
                }
                finally
                {
                    Interlocked.Exchange(ref _isLoading, 0);
                }
            });
        }

        private void ApplyFilter()
        {
            string? selectedName = SelectedService?.Name;
            IEnumerable<ServiceItem> query = _allServices;

            if (!string.IsNullOrEmpty(SearchText))
            {
                string search = SearchText.Trim();
                query = query.Where(s => s.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                         s.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                         s.Pid.ToString().Contains(search));
            }

            var filtered = query.ToList();

            // Update existing ObservableCollection in-place so scrolling & selection stay rock solid
            var existingByName = new Dictionary<string, ServiceItem>(DisplayedServices.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var item in DisplayedServices)
            {
                existingByName[item.Name] = item;
            }

            var targetNames = new HashSet<string>(filtered.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);

            for (int i = DisplayedServices.Count - 1; i >= 0; i--)
            {
                if (!targetNames.Contains(DisplayedServices[i].Name))
                {
                    DisplayedServices.RemoveAt(i);
                }
            }

            for (int i = 0; i < filtered.Count; i++)
            {
                var fresh = filtered[i];
                if (existingByName.TryGetValue(fresh.Name, out var existing))
                {
                    existing.DisplayName = fresh.DisplayName;
                    existing.Pid = fresh.Pid;
                    existing.Status = fresh.Status;
                    existing.StartType = fresh.StartType;
                    existing.LogOnAs = fresh.LogOnAs;
                    existing.Description = fresh.Description;

                    int currentIndex = DisplayedServices.IndexOf(existing);
                    if (currentIndex != i && currentIndex >= 0)
                    {
                        DisplayedServices.Move(currentIndex, i);
                    }
                }
                else
                {
                    DisplayedServices.Insert(i, fresh);
                }
            }

            if (!string.IsNullOrEmpty(selectedName))
            {
                var match = DisplayedServices.FirstOrDefault(s => s.Name.Equals(selectedName, StringComparison.OrdinalIgnoreCase));
                if (match != null && !ReferenceEquals(SelectedService, match))
                {
                    _selectedService = match;
                    OnPropertyChanged(nameof(SelectedService));
                }
            }
        }

        private static string NormalizeStartTypeDisplay(string raw) => raw switch
        {
            "Auto" or "Automatic" or "Automático" => "Automático",
            "Automatic (Delayed)" or "Automático (Atrasado)" => "Automático (Atrasado)",
            "Manual" => "Manual",
            "Disabled" or "Desativado" => "Desativado",
            "Boot" => "Boot",
            "System" => "Sistema",
            _ => raw
        };

        private bool CanInteractWithService(object? obj)
        {
            var target = obj as ServiceItem ?? SelectedService;
            return target != null && !IsBusy;
        }

        private bool CanStartService(object? obj)
        {
            var target = obj as ServiceItem ?? SelectedService;
            return target != null && !IsBusy && !string.Equals(target.Status, "Running", StringComparison.OrdinalIgnoreCase);
        }

        private bool CanStopService(object? obj)
        {
            var target = obj as ServiceItem ?? SelectedService;
            return target != null && !IsBusy && string.Equals(target.Status, "Running", StringComparison.OrdinalIgnoreCase);
        }

        private void ExecuteStart(object? obj)
        {
            var target = obj as ServiceItem ?? SelectedService;
            if (target == null) return;

            string serviceName = target.Name;
            string displayName = target.DisplayName;
            IsBusy = true;

            Task.Run(() =>
            {
                var res = WinApi.StartWindowsService(serviceName);
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    IsBusy = false;
                    if (res.Success)
                    {
                        LoadServicesAsync();
                    }
                    else
                    {
                        MessageBox.Show(
                            $"Não foi possível iniciar o serviço \"{displayName}\":\n\n{res.Message}",
                            res.ErrorCode == 5 ? "Acesso Negado" : "Erro ao Iniciar Serviço",
                            MessageBoxButton.OK,
                            res.ErrorCode == 5 ? MessageBoxImage.Warning : MessageBoxImage.Error);
                    }
                });
            });
        }

        private void ExecuteStop(object? obj)
        {
            var target = obj as ServiceItem ?? SelectedService;
            if (target == null) return;

            string serviceName = target.Name;
            string displayName = target.DisplayName;
            IsBusy = true;

            Task.Run(() =>
            {
                var res = WinApi.StopWindowsService(serviceName);
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    IsBusy = false;
                    if (res.Success)
                    {
                        LoadServicesAsync();
                    }
                    else
                    {
                        MessageBox.Show(
                            $"Não foi possível parar o serviço \"{displayName}\":\n\n{res.Message}",
                            res.ErrorCode == 5 ? "Acesso Negado" : "Erro ao Parar Serviço",
                            MessageBoxButton.OK,
                            res.ErrorCode == 5 ? MessageBoxImage.Warning : MessageBoxImage.Error);
                    }
                });
            });
        }

        private void ExecuteRestart(object? obj)
        {
            var target = obj as ServiceItem ?? SelectedService;
            if (target == null) return;

            string serviceName = target.Name;
            string displayName = target.DisplayName;
            IsBusy = true;

            Task.Run(() =>
            {
                if (string.Equals(target.Status, "Running", StringComparison.OrdinalIgnoreCase))
                {
                    var stopRes = WinApi.StopWindowsService(serviceName);
                    if (!stopRes.Success)
                    {
                        Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            IsBusy = false;
                            MessageBox.Show(
                                $"Não foi possível parar o serviço \"{displayName}\" para reiniciar:\n\n{stopRes.Message}",
                                stopRes.ErrorCode == 5 ? "Acesso Negado" : "Erro ao Reiniciar Serviço",
                                MessageBoxButton.OK,
                                stopRes.ErrorCode == 5 ? MessageBoxImage.Warning : MessageBoxImage.Error);
                        });
                        return;
                    }
                }

                var startRes = WinApi.StartWindowsService(serviceName);
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    IsBusy = false;
                    if (startRes.Success)
                    {
                        LoadServicesAsync();
                    }
                    else
                    {
                        MessageBox.Show(
                            $"Não foi possível iniciar o serviço \"{displayName}\" após parar:\n\n{startRes.Message}",
                            startRes.ErrorCode == 5 ? "Acesso Negado" : "Erro ao Reiniciar Serviço",
                            MessageBoxButton.OK,
                            startRes.ErrorCode == 5 ? MessageBoxImage.Warning : MessageBoxImage.Error);
                        LoadServicesAsync();
                    }
                });
            });
        }

        private void ExecuteChangeStartType(object? obj)
        {
            var target = SelectedService;
            if (target == null) return;

            string newStartType = obj as string ?? SelectedStartupType;
            if (string.IsNullOrWhiteSpace(newStartType)) return;

            string serviceName = target.Name;
            string displayName = target.DisplayName;
            string normalizedDisplay = NormalizeStartTypeDisplay(newStartType);
            IsBusy = true;

            Task.Run(() =>
            {
                var res = WinApi.SetServiceStartType(serviceName, normalizedDisplay);
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    IsBusy = false;
                    if (res.Success)
                    {
                        target.StartType = normalizedDisplay;
                        SelectedStartupType = normalizedDisplay;
                        LoadServicesAsync();
                    }
                    else
                    {
                        MessageBox.Show(
                            $"Não foi possível alterar o tipo de arranque de \"{displayName}\" para \"{normalizedDisplay}\":\n\n{res.Message}",
                            res.ErrorCode == 5 ? "Acesso Negado" : "Erro ao Alterar Tipo de Arranque",
                            MessageBoxButton.OK,
                            res.ErrorCode == 5 ? MessageBoxImage.Warning : MessageBoxImage.Error);
                    }
                });
            });
        }
    }
}
