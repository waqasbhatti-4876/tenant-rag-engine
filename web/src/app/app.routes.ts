import { Routes, UrlMatchResult, UrlSegment } from '@angular/router';
import { adminGuard, signedInGuard, signedOutGuard } from './core/auth/auth.guards';

/**
 * /chat and /chat/:sessionId as one route, so the page stays when a new chat gets its id after the
 * first answer (two routes would build the page again, and load the chat that is already shown).
 */
export function chatMatcher(segments: UrlSegment[]): UrlMatchResult | null {
  if (segments[0]?.path !== 'chat' || segments.length > 2) {
    return null;
  }
  return { consumed: segments, posParams: segments[1] ? { sessionId: segments[1] } : {} };
}

// Every page is lazy-loaded: the login page does not download the chat (06 §2).
export const routes: Routes = [
  {
    path: 'login',
    canMatch: [signedOutGuard],
    title: 'Sign in · TenantRAG',
    loadComponent: () => import('./features/auth/login.page').then((m) => m.LoginPage),
  },
  {
    path: '',
    canMatch: [signedInGuard],
    loadComponent: () => import('./layout/shell').then((m) => m.Shell),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'documents' },
      {
        path: 'documents',
        title: 'Documents · TenantRAG',
        loadComponent: () =>
          import('./features/documents/documents.page').then((m) => m.DocumentsPage),
      },
      {
        matcher: chatMatcher,
        title: 'Chat · TenantRAG',
        loadComponent: () => import('./features/chat/chat.page').then((m) => m.ChatPage),
      },
      {
        // Admins only (05 §2); the evals page joins usage here in Week 4.
        path: 'admin',
        canMatch: [adminGuard],
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'usage' },
          {
            path: 'usage',
            title: 'Usage · TenantRAG',
            loadComponent: () => import('./features/admin/usage.page').then((m) => m.UsagePage),
          },
        ],
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
