using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ControlDrawings.Core.ViewModels;

namespace ControlDrawings.App.Views;

public partial class SetupView : UserControl
{
    public SetupView()
    {
        InitializeComponent();
        // หน้าตั้งค่าใหม่ทุกครั้ง: ล้างช่องรหัสผ่านและให้พิมพ์ชื่อผู้ใช้ได้ทันที
        DataContextChanged += (_, _) =>
        {
            PasswordBox.Clear();
            if (DataContext is SetupViewModel)
                Dispatcher.InvokeAsync(() => { UserNameBox.Focus(); }, DispatcherPriority.Input);
        };
    }

    // PasswordBox ไม่รองรับ binding (เพื่อไม่ให้รหัสอยู่ใน property ที่ใครก็อ่านได้) จึงส่งค่าเอง
    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SetupViewModel vm) vm.Password = PasswordBox.Password;
    }
}
