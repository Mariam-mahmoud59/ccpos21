using System;
using System.Threading.Tasks;
using POSSystem.Models;
using POSSystem.Services.Interfaces;

namespace POSSystem.Services;

/// <summary>
/// Interface for centralized permission checking.
/// </summary>
public interface IPermissionService
{
    bool CanProcessRefunds();
    bool CanManageBranches();
    bool CanAccessAllBranches();
    bool CanViewReports();
    bool CanManageStaff();
    bool CanAccessSettings();
    bool CanDeleteTransactions();
    bool CanApplyDiscounts();
    Task<StaffMember?> GetCurrentStaffAsync();
}
