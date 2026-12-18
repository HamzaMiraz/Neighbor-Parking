import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/auth';
import { unsavedChangesGuard } from './features/community/unsaved.guard';

export const routes: Routes = [
  {
    path: 'login',
    canActivate: [guestGuard],
    title: 'Sign in · NeighborParking',
    loadComponent: () => import('./features/auth/auth.page').then(m => m.AuthPage),
    data: { mode: 'login' },
  },
  {
    path: 'register',
    canActivate: [guestGuard],
    title: 'Create account · NeighborParking',
    loadComponent: () => import('./features/auth/auth.page').then(m => m.AuthPage),
    data: { mode: 'register' },
  },
  {
    path: '',
    canActivate: [authGuard],
    children: [
      { path: '', title: 'Your communities · NeighborParking', loadComponent: () => import('./features/dashboard/dashboard.page').then(m => m.DashboardPage) },
      { path: 'discover', title: 'Discover · NeighborParking', loadComponent: () => import('./features/dashboard/discover.page').then(m => m.DiscoverPage) },
      { path: 'profile', title: 'Profile · NeighborParking', loadComponent: () => import('./features/profile/profile.page').then(m => m.ProfilePage) },
      {
        path: 'communities/:communityId',
        loadComponent: () => import('./features/community/community.shell').then(m => m.CommunityShell),
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'map' },
          { path: 'map', title: 'Live map · NeighborParking', loadComponent: () => import('./features/community/map.page').then(m => m.MapPage) },
          { path: 'members', title: 'Members · NeighborParking', loadComponent: () => import('./features/community/members.page').then(m => m.MembersPage) },
          { path: 'requests', title: 'Join requests · NeighborParking', loadComponent: () => import('./features/community/requests.page').then(m => m.RequestsPage) },
          {
            path: 'designer',
            title: 'Grid designer · NeighborParking',
            canDeactivate: [unsavedChangesGuard],
            loadComponent: () => import('./features/community/designer.page').then(m => m.DesignerPage),
          },
          { path: 'activity', title: 'Activity · NeighborParking', loadComponent: () => import('./features/community/activity.page').then(m => m.ActivityPage) },
          { path: 'settings', title: 'Settings · NeighborParking', loadComponent: () => import('./features/community/settings.page').then(m => m.SettingsPage) },
        ],
      },
    ],
  },
  { path: '**', title: 'Not found · NeighborParking', loadComponent: () => import('./features/errors/not-found.page').then(m => m.NotFoundPage) },
];
