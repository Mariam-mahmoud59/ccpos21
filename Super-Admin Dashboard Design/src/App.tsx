import React, { useState, useEffect } from "react";
import { LoginPage } from "./components/LoginPage";
import { Sidebar } from "./components/Sidebar";
import { Header } from "./components/Header";
import { Dashboard } from "./components/Dashboard";
import { TenantManagement } from "./components/TenantManagement";
import { Analytics } from "./components/Analytics";
import { Settings } from "./components/Settings";
import {
  signIn,
  signUp,
  signOut,
  getSession,
} from "./utils/supabase/client";

import { I18nProvider } from "./utils/I18nContext";
import { getAdminMe } from "./api/adminClient";

export default function App() {
  const [isAuthenticated, setIsAuthenticated] = useState(false);
  const [activePage, setActivePage] = useState("dashboard");
  const [user, setUser] = useState<{
    email: string;
    role: string;
    fullName: string;
  } | null>(null);
  const [loading, setLoading] = useState(true);
  const [authLoading, setAuthLoading] = useState(false);
  const [authError, setAuthError] = useState("");

  // Check for existing session on mount
  useEffect(() => {
    checkSession();
  }, []);

  // Check session and verify authorization via Admin API
  const checkSession = async () => {
    try {
      const session = await getSession();
      if (session?.access_token && session.user) {
        console.log("Session found, verifying super admin authorization...");

        // Verify authorization via Admin API - single source of truth
        const adminResult = await getAdminMe();

        if (adminResult.success && adminResult.data) {
          console.log("Authorization verified:", adminResult.data);
          setUser({
            email: adminResult.data.email,
            role: "super_admin",
            fullName: session.user.user_metadata?.full_name || "",
          });
          setIsAuthenticated(true);
        } else {
          // Not authorized - clear session silently
          console.log("Not authorized as super admin, clearing session...");
          await signOut();
        }
      }
    } catch (error) {
      console.error("Session check error:", error);
    } finally {
      setLoading(false);
    }
  };

  const handleLogin = async (
    email: string,
    password: string,
  ) => {
    setAuthLoading(true);
    setAuthError("");

    try {
      console.log("Attempting login for:", email);
      const { session, user } = await signIn(email, password);
      console.log("Login response received, has session:", !!session);

      if (session?.access_token && user) {
        console.log("Supabase login successful, verifying super admin authorization...");

        // Verify super admin authorization via Thin Admin API
        const adminResult = await getAdminMe();
        console.log("Admin API response:", adminResult);

        if (adminResult.success && adminResult.data) {
          // User is authorized as super admin
          const userData = {
            email: adminResult.data.email || user.email || email,
            role: "super_admin",
            fullName: user.user_metadata?.full_name || "",
          };

          console.log("User authorized:", userData);

          setUser(userData);
          setIsAuthenticated(true);
          console.log("Login and authorization successful!");
        } else {
          // Not authorized - sign out and show error
          console.error("Not authorized as super admin:", adminResult.error);
          await signOut();
          throw new Error(
            adminResult.error?.message || "Not authorized as super admin"
          );
        }
      } else {
        throw new Error(
          "Login failed: No session token received",
        );
      }
    } catch (error: any) {
      console.error("Login error:", error);
      let errorMessage = "Login failed. Please try again.";

      if (error.message?.includes("Invalid login credentials")) {
        errorMessage = "Invalid email or password.";
      } else if (error.message?.includes("Email not confirmed")) {
        errorMessage = "Email not confirmed. Please check your email.";
      } else if (error.message) {
        errorMessage = error.message;
      }

      setAuthError(errorMessage);
    } finally {
      setAuthLoading(false);
    }
  };

  const handleSignup = async (
    email: string,
    password: string,
    fullName: string,
  ) => {
    setAuthLoading(true);
    setAuthError("");

    try {
      console.log("Starting signup process...");

      // Sign up with user-provided credentials
      const result = await signUp(email, password, fullName);
      console.log("Signup successful, result:", result);

      if (result.success) {
        // Automatically sign in after signup
        console.log("Signup succeeded, attempting auto-login...");
        await new Promise((resolve) => setTimeout(resolve, 1000));
        await handleLogin(email, password);
      } else {
        throw new Error("Signup failed: No success confirmation from server");
      }
    } catch (error: any) {
      console.error("Signup error:", error);
      const errorMessage = error?.message || "Failed to create account. Please try again.";
      setAuthError(errorMessage);
      setAuthLoading(false);
    }
  };

  const handleLogout = async () => {
    try {
      await signOut();
      setIsAuthenticated(false);
      setUser(null);
      setActivePage("dashboard");
    } catch (error) {
      console.error("Logout error:", error);
    }
  };

  // Show loading state while checking session
  if (loading) {
    return (
      <div className="dark min-h-screen bg-background flex items-center justify-center">
        <div className="text-foreground">Loading...</div>
      </div>
    );
  }

  if (!isAuthenticated) {
    return (
      <I18nProvider>
        <LoginPage
          onLogin={handleLogin}
          onSignup={handleSignup}
          error={authError}
          loading={authLoading}
        />
      </I18nProvider>
    );
  }

  return (
    <I18nProvider>
      <div className="dark min-h-screen bg-background flex">
        <Sidebar
          activePage={activePage}
          onNavigate={setActivePage}
        />

        <div className="flex-1 flex flex-col min-h-screen">
          <Header
            onLogout={handleLogout}
            userName={user?.fullName || "Admin"}
            userRole={user?.role || "admin"}
          />

          <main className="flex-1 p-6 overflow-y-auto">
            {activePage === "dashboard" && <Dashboard />}
            {activePage === "tenants" && <TenantManagement />}
            {activePage === "analytics" && <Analytics />}
            {activePage === "settings" && <Settings />}
          </main>
        </div>
      </div>
    </I18nProvider>
  );
}