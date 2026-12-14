import { Routes } from '@angular/router';
import { editorGuard, operatorGuard } from './auth/demo-session';

const loadEditor = () =>
  import('./editor/editor-dashboard').then(({ EditorDashboard }) => EditorDashboard);

// The two editor URLs share a component. Route data selects its revision mode.
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'home' },
  {
    path: 'home',
    title: 'Esplora gli itinerari | GYI',
    loadComponent: () => import('./home/home').then(({ Home }) => Home),
  },
  {
    path: 'riepilogo',
    children: [
      {
        path: '**',
        title: 'Riepilogo condiviso | GYI',
        loadComponent: () => import('./home/shared-route').then(({ SharedRoute }) => SharedRoute),
      },
    ],
  },
  {
    path: 'editor/:id/modifica',
    title: 'Modifica itinerario | GYI',
    loadComponent: loadEditor,
    canActivate: [editorGuard],
    data: { edit: true },
  },
  {
    path: 'editor/:id',
    title: 'Area editor | GYI',
    loadComponent: loadEditor,
    canActivate: [editorGuard],
  },
  {
    path: 'operatore',
    title: 'Area operatore | GYI',
    loadComponent: () =>
      import('./operator/operator-dashboard').then(({ OperatorDashboard }) => OperatorDashboard),
    canActivate: [operatorGuard],
  },
];
