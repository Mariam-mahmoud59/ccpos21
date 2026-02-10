import { createClient as createSupabaseClient } from '@supabase/supabase-js';
import { projectId, publicAnonKey } from './info';

// Use environment variables with fallback to info.tsx for backwards compatibility
const supabaseUrl = import.meta.env.VITE_SUPABASE_URL || `https://${projectId}.supabase.co`;
const supabaseAnonKey = import.meta.env.VITE_SUPABASE_ANON_KEY || publicAnonKey;

// Create a singleton Supabase client for the frontend with proper configuration
export const supabase = createSupabaseClient(supabaseUrl, supabaseAnonKey, {
  auth: {
    persistSession: true,
    autoRefreshToken: true,
    detectSessionInUrl: false
  }
});

// Helper function to get the current session
export async function getSession() {
  try {
    const { data: { session }, error } = await supabase.auth.getSession();
    if (error) {
      console.error('Error getting session:', error);
      return null;
    }
    return session;
  } catch (error) {
    console.error('Exception getting session:', error);
    return null;
  }
}

// Helper function to sign up - uses user-provided password only
export async function signUp(email: string, password: string, fullName: string) {
  try {
    const { data, error } = await supabase.auth.signUp({
      email,
      password,
      options: {
        data: {
          full_name: fullName
        }
      }
    });

    if (error) {
      console.error('Supabase signup error:', error);
      throw error;
    }

    if (!data || !data.user) {
      throw new Error('No user data returned from signup');
    }

    console.log('Signup successful:', { userId: data.user.id, email: data.user.email });

    return {
      success: true,
      user: data.user
    };
  } catch (error: any) {
    console.error('Signup error details:', error);
    throw error;
  }
}

// Helper function to sign in - uses Supabase client directly
export async function signIn(email: string, password: string) {
  try {
    console.log('Attempting to sign in with email:', email);

    const { data, error } = await supabase.auth.signInWithPassword({
      email,
      password
    });

    if (error) {
      console.error('Supabase sign in error:', error);
      throw error;
    }

    if (!data || !data.session) {
      throw new Error('No session returned from sign in');
    }

    console.log('Sign in successful, session created');

    return {
      session: data.session,
      user: data.user
    };
  } catch (error: any) {
    console.error('Sign in error:', error);
    throw error;
  }
}

// Helper function to sign out
export async function signOut() {
  const { error } = await supabase.auth.signOut();
  if (error) {
    throw error;
  }
}