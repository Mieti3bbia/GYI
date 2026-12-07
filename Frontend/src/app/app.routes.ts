import { Routes } from '@angular/router';
import { editorGuard, operatorGuard } from './auth/demo-session';

const loadEditor = () =>
  import('./editor/editor-dashboard').then(({ EditorDashboard }) => EditorDashboard);

// The two editor URLs share a component. Route data selects its revision mode.
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'home' },
  {
    path: 'home',
    loadComponent: () => import('./home/home').then(({ Home }) => Home),
  },
  {
    path: 'editor/:id/modifica',
    loadComponent: loadEditor,
    canActivate: [editorGuard],
    data: { edit: true },
  },
  {
    path: 'editor/:id',
    loadComponent: loadEditor,
    canActivate: [editorGuard],
  },
  {
    path: 'operatore',
    loadComponent: () =>
      import('./operator/operator-dashboard').then(({ OperatorDashboard }) => OperatorDashboard),
    canActivate: [operatorGuard],
  },
];
