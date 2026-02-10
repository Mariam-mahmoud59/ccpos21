using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using ClosedXML.Excel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using POSSystem.Data.Interfaces;
using POSSystem.Models;

namespace POSSystem.ViewModels;

/// <summary>
/// ViewModel for Customer Management with CRUD operations.
/// </summary>
public partial class CustomerManagementViewModel : ObservableObject
{
    private readonly IDataService _dataService;

    [ObservableProperty]
    private ObservableCollection<Customer> _customers = new();

    [ObservableProperty]
    private Customer? _selectedCustomer;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isDialogOpen;

    [ObservableProperty]
    private bool _isEditMode;

    [ObservableProperty]
    private string _searchText = string.Empty;

    // Dialog form fields
    [ObservableProperty]
    private string _dialogName = string.Empty;

    [ObservableProperty]
    private string _dialogPhone = string.Empty;

    [ObservableProperty]
    private string _dialogEmail = string.Empty;

    [ObservableProperty]
    private string _dialogAddress = string.Empty;

    [ObservableProperty]
    private string _dialogNotes = string.Empty;

    [ObservableProperty]
    private decimal _dialogLoyaltyPoints;

    public CustomerManagementViewModel(IDataService dataService)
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
        await LoadCustomersAsync();
    }

    partial void OnSearchTextChanged(string value) => _ = SearchCustomersAsync();

    [RelayCommand]
    private async Task LoadCustomersAsync()
    {
        IsLoading = true;
        try
        {
            var customers = await _dataService.GetCustomersAsync();
            Customers = new ObservableCollection<Customer>(customers);
            Debug.WriteLine($"[CustomerManagement] Loaded {Customers.Count} customers");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CustomerManagement] Error loading customers: {ex.Message}");
            MessageBox.Show($"Failed to load customers: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task SearchCustomersAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            await LoadCustomersAsync();
            return;
        }

        IsLoading = true;
        try
        {
            var allCustomers = await _dataService.GetCustomersAsync();
            var filtered = allCustomers.Where(c =>
                c.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                c.Phone.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                (c.Email?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false));
            
            Customers = new ObservableCollection<Customer>(filtered);
            Debug.WriteLine($"[CustomerManagement] Search '{SearchText}' found {Customers.Count} customers");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CustomerManagement] Search error: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    #region Import Commands

    [RelayCommand]
    private async Task ImportCsvAsync()
    {
        try
        {
            var dialog = new OpenFileDialog
            {
                Filter = "CSV Files (*.csv)|*.csv|All Files (*.*)|*.*",
                Title = "Select CSV File to Import"
            };

            if (dialog.ShowDialog() != true) return;

            IsLoading = true;
            var imported = 0;
            var skipped = 0;
            var lines = await File.ReadAllLinesAsync(dialog.FileName);

            if (lines.Length < 2)
            {
                MessageBox.Show("CSV file is empty or has no data rows.", "Import Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Parse header row to detect column positions
            var headerFields = ParseCsvFields(lines[0]);
            var columnMap = DetectCsvColumnMapping(headerFields);

            Debug.WriteLine($"[CSV Import] Detected columns: {string.Join(", ", columnMap.Keys)}");

            // Parse data rows starting from index 1
            for (int i = 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;

                var fields = ParseCsvFields(line);
                var customer = ParseCustomerCsvRow(fields, columnMap);
                
                if (customer != null && !string.IsNullOrWhiteSpace(customer.Name) && !string.IsNullOrWhiteSpace(customer.Phone))
                {
                    await _dataService.CreateCustomerAsync(customer);
                    imported++;
                }
                else
                {
                    skipped++;
                    Debug.WriteLine($"[CSV Import] Skipped row {i}: {line}");
                }
            }

            await LoadCustomersAsync();
            
            MessageBox.Show($"Import complete!\n\nImported: {imported} customers\nSkipped: {skipped} rows", 
                "CSV Import", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Import] CSV Error: {ex.Message}");
            MessageBox.Show($"Error importing CSV:\n{ex.Message}", "Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task ImportExcelAsync()
    {
        try
        {
            var dialog = new OpenFileDialog
            {
                Filter = "Excel Files (*.xlsx;*.xls)|*.xlsx;*.xls|All Files (*.*)|*.*",
                Title = "Select Excel File to Import"
            };

            if (dialog.ShowDialog() != true) return;

            IsLoading = true;
            var imported = 0;
            var skipped = 0;

            using var workbook = new XLWorkbook(dialog.FileName);
            var worksheet = workbook.Worksheets.First();
            var rows = worksheet.RowsUsed().ToList();

            if (rows.Count < 2)
            {
                MessageBox.Show("Excel file is empty or has no data rows.", "Import Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Parse header row to detect column positions
            var headerRow = rows[0];
            var headers = new List<string>();
            foreach (var cell in headerRow.CellsUsed())
            {
                headers.Add(cell.GetString().Trim());
            }
            var columnMap = DetectCsvColumnMapping(headers);

            Debug.WriteLine($"[Excel Import] Detected columns: {string.Join(", ", columnMap.Keys)}");

            // Parse data rows starting from index 1
            for (int i = 1; i < rows.Count; i++)
            {
                var row = rows[i];
                var fields = new List<string>();
                foreach (var cell in row.CellsUsed())
                {
                    fields.Add(cell.GetString());
                }

                var customer = ParseCustomerCsvRow(fields, columnMap);
                
                if (customer != null && !string.IsNullOrWhiteSpace(customer.Name) && !string.IsNullOrWhiteSpace(customer.Phone))
                {
                    await _dataService.CreateCustomerAsync(customer);
                    imported++;
                }
                else
                {
                    skipped++;
                    Debug.WriteLine($"[Excel Import] Skipped row {i + 1}");
                }
            }

            await LoadCustomersAsync();
            
            MessageBox.Show($"Import complete!\n\nImported: {imported} customers\nSkipped: {skipped} rows", 
                "Excel Import", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Import] Excel Error: {ex.Message}");
            MessageBox.Show($"Error importing Excel:\n{ex.Message}", "Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Detect column mapping from CSV/Excel header row
    /// </summary>
    private Dictionary<string, int> DetectCsvColumnMapping(List<string> headers)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        
        for (int i = 0; i < headers.Count; i++)
        {
            var header = headers[i].Trim().ToLower();
            
            // Name mappings
            if (header.Contains("name") || header.Contains("اسم") || header.Contains("الاسم"))
                map["Name"] = i;
            // Phone mappings
            else if (header.Contains("phone") || header.Contains("mobile") || header.Contains("tel") || 
                     header.Contains("هاتف") || header.Contains("موبايل") || header.Contains("تليفون"))
                map["Phone"] = i;
            // Email mappings
            else if (header.Contains("email") || header.Contains("mail") || header.Contains("بريد"))
                map["Email"] = i;
            // Address mappings
            else if (header.Contains("address") || header.Contains("عنوان"))
                map["Address"] = i;
            // Notes mappings
            else if (header.Contains("note") || header.Contains("ملاحظ"))
                map["Notes"] = i;
        }
        
        return map;
    }

    /// <summary>
    /// Parse a CSV row into a Customer object
    /// </summary>
    private Customer? ParseCustomerCsvRow(List<string> fields, Dictionary<string, int> columnMap)
    {
        try
        {
            var customer = new Customer
            {
                Id = Guid.NewGuid(),
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            string GetField(string key) => columnMap.TryGetValue(key, out var idx) && idx < fields.Count 
                ? fields[idx].Trim() : string.Empty;

            customer.Name = GetField("Name");
            customer.Phone = GetField("Phone");
            customer.Email = string.IsNullOrWhiteSpace(GetField("Email")) ? null : GetField("Email");
            customer.Address = string.IsNullOrWhiteSpace(GetField("Address")) ? null : GetField("Address");
            customer.Notes = string.IsNullOrWhiteSpace(GetField("Notes")) ? null : GetField("Notes");
            customer.LoyaltyPoints = 0;
            customer.TotalSpent = 0;
            customer.TransactionCount = 0;

            return customer;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Parse CSV line handling quoted fields with commas
    /// </summary>
    private List<string> ParseCsvFields(string line)
    {
        var fields = new List<string>();
        var current = "";
        var inQuotes = false;

        foreach (var c in line)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                fields.Add(current.Trim());
                current = "";
            }
            else
            {
                current += c;
            }
        }
        fields.Add(current.Trim());
        return fields;
    }

    #endregion

    [RelayCommand]
    private void OpenAddDialog()
    {
        IsEditMode = false;
        ClearDialogFields();
        IsDialogOpen = true;
    }

    [RelayCommand]
    private void OpenEditDialog(Customer? customer)
    {
        if (customer == null) return;
        
        IsEditMode = true;
        SelectedCustomer = customer;
        
        DialogName = customer.Name;
        DialogPhone = customer.Phone;
        DialogEmail = customer.Email ?? string.Empty;
        DialogAddress = customer.Address ?? string.Empty;
        DialogNotes = customer.Notes ?? string.Empty;
        DialogLoyaltyPoints = customer.LoyaltyPoints;
        
        IsDialogOpen = true;
    }

    [RelayCommand]
    private void CloseDialog()
    {
        IsDialogOpen = false;
        ClearDialogFields();
    }

    [RelayCommand]
    private async Task SaveCustomerAsync()
    {
        if (string.IsNullOrWhiteSpace(DialogName) || string.IsNullOrWhiteSpace(DialogPhone))
        {
            MessageBox.Show("Name and Phone are required.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        IsLoading = true;
        try
        {
            if (IsEditMode && SelectedCustomer != null)
            {
                // Update existing
                SelectedCustomer.Name = DialogName;
                SelectedCustomer.Phone = DialogPhone;
                SelectedCustomer.Email = string.IsNullOrWhiteSpace(DialogEmail) ? null : DialogEmail;
                SelectedCustomer.Address = string.IsNullOrWhiteSpace(DialogAddress) ? null : DialogAddress;
                SelectedCustomer.Notes = string.IsNullOrWhiteSpace(DialogNotes) ? null : DialogNotes;
                SelectedCustomer.LoyaltyPoints = DialogLoyaltyPoints;
                SelectedCustomer.UpdatedAt = DateTime.UtcNow;

                await _dataService.UpdateCustomerAsync(SelectedCustomer);
                Debug.WriteLine($"[CustomerManagement] Updated: {SelectedCustomer.Name}");
            }
            else
            {
                // Create new
                var newCustomer = new Customer
                {
                    Id = Guid.NewGuid(),
                    Name = DialogName,
                    Phone = DialogPhone,
                    Email = string.IsNullOrWhiteSpace(DialogEmail) ? null : DialogEmail,
                    Address = string.IsNullOrWhiteSpace(DialogAddress) ? null : DialogAddress,
                    Notes = string.IsNullOrWhiteSpace(DialogNotes) ? null : DialogNotes,
                    LoyaltyPoints = 0,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                await _dataService.CreateCustomerAsync(newCustomer);
                Debug.WriteLine($"[CustomerManagement] Created: {newCustomer.Name}");
            }

            CloseDialog();
            await LoadCustomersAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CustomerManagement] Save error: {ex.Message}");
            MessageBox.Show($"Failed to save: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task DeleteCustomerAsync(Customer? customer)
    {
        if (customer == null) return;

        var result = MessageBox.Show(
            $"Are you sure you want to delete '{customer.Name}'?",
            "Confirm Delete",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes) return;

        IsLoading = true;
        try
        {
            await _dataService.DeleteCustomerAsync(customer.Id);
            await LoadCustomersAsync();
            Debug.WriteLine($"[CustomerManagement] Deleted: {customer.Name}");
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CustomerManagement] Delete error: {ex.Message}");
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
        DialogPhone = string.Empty;
        DialogEmail = string.Empty;
        DialogAddress = string.Empty;
        DialogNotes = string.Empty;
        DialogLoyaltyPoints = 0;
        SelectedCustomer = null;
    }
}

