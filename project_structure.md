# POS System Project Structure Plan

This document outlines the architecture and structure of the Point of Sale (POS) application.

## 1. High-Level Architecture
The application is a **Desktop WPF Application (.NET 8)** using the **MVVM (Model-View-ViewModel)** pattern. It follows an **Offline-First** approach, using a local SQLite database for speed and reliability, and syncing with a cloud backend (Supabase) when online.

---

## 2. Directory Structure (`src/POSSystem/`)

### **Presentation Layer (UI)**
- **`Views/`**: Contains the XAML files for the user interface.
  - *Examples*: `DashboardView.xaml`, `InventoryView.xaml`, `LoginView.xaml`.
- **`ViewModels/`**: Contains the logic and data state for each view.
  - *Examples*: `DashboardViewModel.cs` (Charts, stats), `InventoryViewModel.cs` (Product list, CRUD).
- **`Converters/`**: Helper classes to transform data for UI display (e.g., Boolean to Visibility).
- **`Resources/`**: Styles, themes, and images.

### **Business Logic & Services**
- **`Services/`**: The core "brain" of the application.
  - **`CloudSyncService.cs`**: **CRITICAL**. Handles 2-way sync between Local DB and Cloud.
  - **`AuthService.cs`**: Handles login and permissions.
  - **`LicenseManager.cs`**: Manages software licensing and validation.
  - **`ThermalReceiptService.cs`**: Printing logic for receipt printers.
  - **`PdfInvoiceService.cs`**: Generates PDF invoices.
- **`Services/Interfaces/`**: Defines contracts for services to enable Dependency Injection (DI) and testing.

### **Data Layer**
- **`Models/`**: Defines the data objects (Database tables).
  - *Examples*: `Product`, `Transaction`, `Customer`, `User`.
- **`Data/`**: Database context and configuration.
  - **`AppDbContext.cs`**: The SQLite database connection (Entity Framework Core).
- **`Migrations/`**: Scripts to update the local database schema.

---

## 3. Backend & API Linking (The "Sync" System)

The app normally runs on the **Local SQLite Database**. A background service constantly syncs data with the **Cloud (Supabase)**.

### **Data Flow**
1. **User Action**: Cashier creates a transaction.
2. **Local Save**: Data saved immediately to `posdata.db` (SQLite). Fast & Offline-ready.
3. **Sync Queue**: The action is logged in a `SyncQueue` table.
4. **Cloud Sync (Background)**:
   - `CloudSyncService` reads the queue.
   - Pushes new data to **Supabase (PostgreSQL)** via REST API / Client Library.
   - Pulls updates from Supabase (e.g., price changes from admin panel) and updates Local DB.

### **External APIs**
- **Supabase**:
  - **Database**: Stores all business data in the cloud.
  - **Auth**: Manages user accounts and roles.
  - **Realtime**: Listens for immediate changes (e.g., "New Order" alerts).
- **Stripe**: Handles credit card payments.
- **SMTP**: Sends email notifications (receipts, alerts).

---

## 4. Deployment
- **`publish/`**: Contains build scripts and the **Inno Setup Script (`.iss`)** to generate the Windows Installer (`.exe`).

## 5. Summary Visual

```
[ UI Layer (WPF) ]  <-- Bindings -->  [ ViewModels ]
       |
       v
[ Service Layer ]
   |-- Auth
   |-- Printing
   |-- Licensing
   |-- CloudSync Service  <----->  [ Supabase (Cloud DB/API) ]
       |
       v
[ Data Access Layer ]
       |
       v
[ Local SQLite DB ]
```
