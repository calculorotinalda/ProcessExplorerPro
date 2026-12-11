using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProcessExplorerPro.Models;
using ProcessExplorerPro.ViewModels;

namespace ProcessExplorerPro.Views
{
    public partial class ServicesView : UserControl
    {
        private readonly ServicesViewModel _viewModel;

        public ServicesView()
        {
            InitializeComponent();
            _viewModel = new ServicesViewModel();
            DataContext = _viewModel;

            Loaded += ServicesView_Loaded;
            Unloaded += ServicesView_Unloaded;
        }

        private void ServicesView_Loaded(object sender, RoutedEventArgs e)
        {
            _viewModel.StartTimer();
        }

        private void ServicesView_Unloaded(object sender, RoutedEventArgs e)
        {
            _viewModel.StopTimer();
        }

        private void DataGridRow_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is DataGridRow row)
            {
                row.IsSelected = true;
                if (row.Item is ServiceItem item)
                {
                    _viewModel.SelectedService = item;
                }
            }
        }
    }
}
