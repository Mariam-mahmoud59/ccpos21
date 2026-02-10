import React, { createContext, useContext, useState, useEffect, ReactNode } from 'react';
import {
    signIn,
    signUp as supabaseSignUp,
    signOut as supabaseSignOut,
    getSession,
} from './supabase/client';
import { getAdminMe } from '../api/adminClient';

interface User {
    email: string;
    role: string;
    fullName: string;
}

interface AuthContextType {
    user: User | null;
    isAuthenticated: boolean;
    loading: boolean;
    authLoading: boolean;
    authError: string;
    login: (email: string, password: string) => Promise<void>;
    signup: (email: string, password: string, fullName: string) => Promise<void>;
    logout: () => Promise<void>;
}

const AuthContext = createContext<AuthContextType | undefined>(undefined);

export function AuthProvider({ children }: { children: ReactNode }) {
    const [user, setUser] = useState<User | null>(null);
    const [isAuthenticated, setIsAuthenticated] = useState(false);
    const [loading, setLoading] = useState(true);
    const [authLoading, setAuthLoading] = useState(false);
    const [authError, setAuthError] = useState("");

    useEffect(() => {
        checkSession();
    }, []);

    // Check session and verify authorization via Admin API
    const checkSession = async () => {
        try {
            const session = await getSession();
            if (session?.access_token && session.user) {
                // Verify authorization via Admin API - single source of truth
                const adminResult = await getAdminMe();

                if (adminResult.success && adminResult.data) {
                    setUser({
                        email: adminResult.data.email,
                        role: "super_admin",
                        fullName: session.user.user_metadata?.full_name || "",
                    });
                    setIsAuthenticated(true);
                } else {
                    // Not authorized - clear session silently
                    await supabaseSignOut();
                }
            }
        } catch (error) {
            console.error("Error checking session:", error);
        } finally {
            setLoading(false);
        }
    };

    const login = async (email: string, password: string) => {
        setAuthLoading(true);
        setAuthError("");
        try {
            const { session, user: supabaseUser } = await signIn(email, password);
            if (session?.access_token && supabaseUser) {
                // Verify super admin authorization via Thin Admin API
                const adminResult = await getAdminMe();

                if (adminResult.success && adminResult.data) {
                    const userData = {
                        email: adminResult.data.email || supabaseUser.email || email,
                        role: "super_admin",
                        fullName: supabaseUser.user_metadata?.full_name || "",
                    };
                    setUser(userData);
                    setIsAuthenticated(true);
                } else {
                    // Not authorized - sign out and show error
                    await supabaseSignOut();
                    throw new Error(adminResult.error?.message || "Not authorized as super admin");
                }
            } else {
                throw new Error("Login failed: No session token received");
            }
        } catch (error: any) {
            console.error("Login error:", error);
            let errorMessage = error.message || "Login failed. Please try again.";
            if (error.message?.includes("Invalid login credentials")) {
                errorMessage = "Invalid email or password.";
            } else if (error.message?.includes("Email not confirmed")) {
                errorMessage = "Email not confirmed. Please check your email.";
            }
            setAuthError(errorMessage);
            throw error;
        } finally {
            setAuthLoading(false);
        }
    };

    const signup = async (email: string, password: string, fullName: string) => {
        setAuthLoading(true);
        setAuthError("");
        try {
            const result = await supabaseSignUp(email, password, fullName);
            if (result.success) {
                await new Promise((resolve) => setTimeout(resolve, 1000));
                await login(email, password);
            } else {
                throw new Error("Signup failed: No success confirmation from server");
            }
        } catch (error: any) {
            setAuthError(error?.message || "Failed to create account. Please try again.");
            throw error;
        } finally {
            setAuthLoading(false);
        }
    };

    const logout = async () => {
        try {
            await supabaseSignOut();
            setIsAuthenticated(false);
            setUser(null);
        } catch (error) {
            console.error("Logout error:", error);
        }
    };

    return (
        <AuthContext.Provider value={{ user, isAuthenticated, loading, authLoading, authError, login, signup, logout }}>
            {children}
        </AuthContext.Provider>
    );
}

export function useAuth() {
    const context = useContext(AuthContext);
    if (context === undefined) {
        throw new Error('useAuth must be used within an AuthProvider');
    }
    return context;
}
