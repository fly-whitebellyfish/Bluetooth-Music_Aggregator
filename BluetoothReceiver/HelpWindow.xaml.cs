using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace BluetoothReceiver;

public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
    }

    private void OpenFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Storage.DirectoryPath);
            Process.Start(new ProcessStartInfo(Storage.DirectoryPath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            Storage.Log("打开数据目录失败：" + ex.Message);
            MessageBox.Show(this, "无法打开数据目录。请检查当前账户的文件夹权限，或复制上方路径到文件资源管理器。",
                "使用帮助", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
