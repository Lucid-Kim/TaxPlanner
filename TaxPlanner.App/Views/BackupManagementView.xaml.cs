using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TaxPlanner.App.ViewModels;

namespace TaxPlanner.App.Views;

public partial class BackupManagementView : UserControl
{
    public BackupManagementView() => InitializeComponent();

    private async void CreateFull(object sender, RoutedEventArgs args) => await CreateAsync(forUser: false);
    private async void CreateUser(object sender, RoutedEventArgs args) => await CreateAsync(forUser: true);

    private async Task CreateAsync(bool forUser)
    {
        if (DataContext is not BackupManagementViewModel { Busy: false } model || !ConfirmPasswordRequired()) { return; }
        var picker = new SaveFileDialog { Filter = "TaxPlanner 암호화 백업 (*.tpbackup)|*.tpbackup",
            DefaultExt = ".tpbackup", FileName = $"TaxPlanner-{DateTime.Now:yyyyMMdd}.tpbackup", OverwritePrompt = true };
        if (picker.ShowDialog(Window.GetWindow(this)) == true)
        {
            var password = Password.Password;
            ClearPasswords();
            await model.SaveAsync(picker.FileName, password, forUser);
        }
    }

    private async void RestoreFile(object sender, RoutedEventArgs args)
    {
        if (DataContext is not BackupManagementViewModel { Busy: false } model) { return; }
        if (string.IsNullOrEmpty(Password.Password))
        {
            MessageBox.Show(Window.GetWindow(this), "복원할 백업의 비밀번호를 입력해 주세요.", "백업 복원",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Password.Focus();
            return;
        }
        var picker = new OpenFileDialog { Filter = "TaxPlanner 암호화 백업 (*.tpbackup)|*.tpbackup", CheckFileExists = true };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) { return; }
        var password = Password.Password;
        ClearPasswords();
        var selected = await model.InspectAsync(picker.FileName, password);
        if (selected is null) { return; }
        var scope = selected.Info.UserId.HasValue
            ? model.ReplaceExistingUser ? "백업에 담긴 사용자의 자료를 가져옵니다. 동일 프로필이 있으면 해당 사용자의 자료를 교체합니다."
                : "백업에 담긴 사용자를 추가합니다. 동일 프로필이 이미 있으면 복원이 중단됩니다."
            : "전체 데이터베이스를 백업 시점의 자료로 교체합니다.";
        if (MessageBox.Show(Window.GetWindow(this), $"백업 생성 {selected.Info.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}\n{scope}\n복원 전 현재 데이터를 암호화하여 보관합니다.",
            "복원 확인", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.RestoreConfirmedAsync(picker.FileName, password, selected);
    }

    private async void SaveSchedule(object sender, RoutedEventArgs args)
    {
        if (DataContext is not BackupManagementViewModel { Busy: false } model) { return; }
        if (model.AutomaticEnabled && !string.IsNullOrEmpty(Password.Password) && !ConfirmPasswordRequired()) { return; }
        var password = Password.Password;
        ClearPasswords();
        await model.SaveScheduleAsync(password);
    }

    private async void DeleteUser(object sender, RoutedEventArgs args) => await ConfirmDeletionAsync(all: false);
    private async void DeleteAll(object sender, RoutedEventArgs args) => await ConfirmDeletionAsync(all: true);

    private async Task ConfirmDeletionAsync(bool all)
    {
        if (DataContext is not BackupManagementViewModel { Busy: false } model || !all && !model.HasUser) { return; }
        var target = all ? "모든 사용자의 급여·공제·가구 및 결과 기록" : $"‘{model.UserLabel}’ 사용자의 급여·공제·가구 및 결과 기록";
        if (MessageBox.Show(Window.GetWindow(this), $"{target}을 삭제할까요?\n삭제는 되돌릴 수 없으며 보관 중인 백업 파일은 별도로 관리합니다.",
            "사용자 데이터 삭제", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.DeleteConfirmedAsync(all);
    }

    private bool ConfirmPasswordRequired()
    {
        if (Password.Password.Length >= 12 && Password.Password == Confirmation.Password) { return true; }
        MessageBox.Show(Window.GetWindow(this), "12자 이상의 비밀번호를 입력하고 확인 값과 일치시켜 주세요.", "백업 비밀번호",
            MessageBoxButton.OK, MessageBoxImage.Information);
        Password.Focus();
        return false;
    }

    private void ClearPasswords()
    {
        Password.Clear();
        Confirmation.Clear();
    }
}
