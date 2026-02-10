using System;
using System.Diagnostics;
using System.Threading.Tasks;
using POSSystem.Data.Interfaces;
using POSSystem.Models;
using POSSystem.Services.Interfaces;

namespace POSSystem.Services;

/// <summary>
/// Centralized service for checking staff permissions.
/// Reads from current tenant context and cached staff record.
/// </summary>
public class PermissionService : IPermissionService
{
    private readonly IDataService _dataService;
    private readonly ITenantContext _tenantContext;
    private StaffMember? _cachedStaff;
    private Guid? _cachedStaffId;

    public PermissionService(IDataService dataService, ITenantContext tenantContext)
    {
        _dataService = dataService;
        _tenantContext = tenantContext;
    }

    /// <inheritdoc />
    public async Task<StaffMember?> GetCurrentStaffAsync()
    {
        var currentStaffId = _tenantContext.CurrentStaffId;
        
        // Return cached if same staff
        if (_cachedStaffId == currentStaffId && _cachedStaff != null)
        {
            return _cachedStaff;
        }

        if (currentStaffId == null)
        {
            _cachedStaff = null;
            _cachedStaffId = null;
            return null;
        }

        try
        {
            var staffMembers = await _dataService.GetActiveStaffMembersAsync();
            _cachedStaff = null;
            foreach (var staff in staffMembers)
            {
                if (staff.Id == currentStaffId)
                {
                    _cachedStaff = staff;
                    break;
                }
            }
            _cachedStaffId = currentStaffId;
            return _cachedStaff;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Permission] Error getting staff: {ex.Message}");
            return null;
        }
    }

    private StaffMember? GetCachedStaff()
    {
        // Sync wrapper - try to use cached value
        if (_cachedStaffId == _tenantContext.CurrentStaffId && _cachedStaff != null)
        {
            return _cachedStaff;
        }
        
        // Fallback - return null if not cached (permission will deny)
        return _cachedStaff;
    }

    /// <inheritdoc />
    public bool CanProcessRefunds()
    {
        var staff = GetCachedStaff();
        return staff?.CanProcessRefunds ?? false;
    }

    /// <inheritdoc />
    public bool CanManageBranches()
    {
        var staff = GetCachedStaff();
        return staff?.CanManageBranches ?? false;
    }

    /// <inheritdoc />
    public bool CanAccessAllBranches()
    {
        var staff = GetCachedStaff();
        return staff?.CanAccessAllBranches ?? false;
    }

    /// <inheritdoc />
    public bool CanViewReports()
    {
        var staff = GetCachedStaff();
        return staff?.CanViewReports ?? false;
    }

    /// <inheritdoc />
    public bool CanManageStaff()
    {
        var staff = GetCachedStaff();
        return staff?.CanManageStaff ?? false;
    }

    /// <inheritdoc />
    public bool CanAccessSettings()
    {
        var staff = GetCachedStaff();
        return staff?.CanAccessSettings ?? false;
    }

    /// <inheritdoc />
    public bool CanDeleteTransactions()
    {
        var staff = GetCachedStaff();
        return staff?.CanDeleteTransactions ?? false;
    }

    /// <inheritdoc />
    public bool CanApplyDiscounts()
    {
        var staff = GetCachedStaff();
        return staff?.CanApplyDiscounts ?? false;
    }
}
