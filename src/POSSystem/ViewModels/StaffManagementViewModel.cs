using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSSystem.Data.Interfaces;
using POSSystem.Models;

namespace POSSystem.ViewModels;

/// <summary>
/// ViewModel for Staff Management with CRUD operations.
/// </summary>
public partial class StaffManagementViewModel : ObservableObject
{
    private readonly IDataService _dataService;

    [ObservableProperty]
    private ObservableCollection<StaffMember> _staffMembers = new();

    [ObservableProperty]
    private StaffMember? _selectedStaff;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isDialogOpen;

    [ObservableProperty]
    private bool _isEditMode;

    // Dialog form fields
    [ObservableProperty]
    private string _dialogName = string.Empty;

    [ObservableProperty]
    private string _dialogPin = string.Empty;

    [ObservableProperty]
    private PermissionLevel _dialogLevel = PermissionLevel.Cashier;

    [ObservableProperty]
    private bool _dialogIsActive = true;

    [ObservableProperty]
    private bool _dialogCanProcessRefunds;

    [ObservableProperty]
    private bool _dialogCanViewReports;

    [ObservableProperty]
    private bool _dialogCanManageStaff;

    [ObservableProperty]
    private bool _dialogCanAccessSettings;

    [ObservableProperty]
    private bool _dialogCanApplyDiscounts;

    public PermissionLevel[] PermissionLevels => Enum.GetValues<PermissionLevel>();

    public StaffManagementViewModel(IDataService dataService)
    {
        _dataService = dataService;
    }

    #region Navigation
    public event EventHandler<string>? NavigationRequested;

    [RelayCommand]
    private void BackToDashboard() => NavigationRequested?.Invoke(this, "Dashboard");
    #endregion

    public async Task InitializeAsync()
    {
        await LoadStaffAsync();
    }

    [RelayCommand]
    private async Task LoadStaffAsync()
    {
        IsLoading = true;
        try
        {
            var staff = await _dataService.GetActiveStaffMembersAsync();
            StaffMembers = new ObservableCollection<StaffMember>(staff);
            Debug.WriteLine($"[StaffManagement] Loaded {StaffMembers.Count} staff members");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[StaffManagement] Error loading staff: {ex.Message}");
            MessageBox.Show($"Failed to load staff: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void OpenAddDialog()
    {
        IsEditMode = false;
        ClearDialogFields();
        IsDialogOpen = true;
    }

    [RelayCommand]
    private void OpenEditDialog(StaffMember? staff)
    {
        if (staff == null) return;
        
        IsEditMode = true;
        SelectedStaff = staff;
        
        DialogName = staff.Name;
        DialogPin = staff.Pin;
        DialogLevel = staff.Level;
        DialogIsActive = staff.IsActive;
        DialogCanProcessRefunds = staff.CanProcessRefunds;
        DialogCanViewReports = staff.CanViewReports;
        DialogCanManageStaff = staff.CanManageStaff;
        DialogCanAccessSettings = staff.CanAccessSettings;
        DialogCanApplyDiscounts = staff.CanApplyDiscounts;
        
        IsDialogOpen = true;
    }

    [RelayCommand]
    private void CloseDialog()
    {
        IsDialogOpen = false;
        ClearDialogFields();
    }

    [RelayCommand]
    private async Task SaveStaffAsync()
    {
        if (string.IsNullOrWhiteSpace(DialogName) || string.IsNullOrWhiteSpace(DialogPin))
        {
            MessageBox.Show("Name and PIN are required.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        IsLoading = true;
        try
        {
            if (IsEditMode && SelectedStaff != null)
            {
                // Update existing
                SelectedStaff.Name = DialogName;
                SelectedStaff.Pin = DialogPin;
                SelectedStaff.Level = DialogLevel;
                SelectedStaff.IsActive = DialogIsActive;
                SelectedStaff.CanProcessRefunds = DialogCanProcessRefunds;
                SelectedStaff.CanViewReports = DialogCanViewReports;
                SelectedStaff.CanManageStaff = DialogCanManageStaff;
                SelectedStaff.CanAccessSettings = DialogCanAccessSettings;
                SelectedStaff.CanApplyDiscounts = DialogCanApplyDiscounts;
                SelectedStaff.UpdatedAt = DateTime.UtcNow;

                await _dataService.UpdateStaffMemberAsync(SelectedStaff);
                Debug.WriteLine($"[StaffManagement] Updated: {SelectedStaff.Name}");
            }
            else
            {
                // Create new
                var newStaff = new StaffMember
                {
                    Id = Guid.NewGuid(),
                    Name = DialogName,
                    Pin = DialogPin,
                    Level = DialogLevel,
                    IsActive = DialogIsActive,
                    CanProcessRefunds = DialogCanProcessRefunds,
                    CanViewReports = DialogCanViewReports,
                    CanManageStaff = DialogCanManageStaff,
                    CanAccessSettings = DialogCanAccessSettings,
                    CanApplyDiscounts = DialogCanApplyDiscounts,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                await _dataService.AddStaffMemberAsync(newStaff);
                Debug.WriteLine($"[StaffManagement] Created: {newStaff.Name}");
            }

            CloseDialog();
            await LoadStaffAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[StaffManagement] Save error: {ex.Message}");
            MessageBox.Show($"Failed to save: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task DeleteStaffAsync(StaffMember? staff)
    {
        if (staff == null) return;

        var result = MessageBox.Show(
            $"Are you sure you want to delete '{staff.Name}'?",
            "Confirm Delete",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes) return;

        IsLoading = true;
        try
        {
            // Soft delete - just deactivate
            staff.IsActive = false;
            staff.UpdatedAt = DateTime.UtcNow;
            await _dataService.UpdateStaffMemberAsync(staff);
            
            await LoadStaffAsync();
            Debug.WriteLine($"[StaffManagement] Deleted: {staff.Name}");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[StaffManagement] Delete error: {ex.Message}");
            MessageBox.Show($"Failed to delete: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ClearDialogFields()
    {
        DialogName = string.Empty;
        DialogPin = string.Empty;
        DialogLevel = PermissionLevel.Cashier;
        DialogIsActive = true;
        DialogCanProcessRefunds = false;
        DialogCanViewReports = false;
        DialogCanManageStaff = false;
        DialogCanAccessSettings = false;
        DialogCanApplyDiscounts = false;
        SelectedStaff = null;
    }
}
