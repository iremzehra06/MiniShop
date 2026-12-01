import { Component, inject } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideRouter, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService, adminGuard, authGuard, jwtInterceptor, refreshInterceptor } from './app/core/auth';

@Component({
  selector: 'app-root',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  template: `
    <header>
      <a class="brand" routerLink="/products">Mini<span>Shop</span></a>
      <nav aria-label="Ana menü">
        <a routerLink="/products" routerLinkActive="active">Ürünler</a>
        @if (auth.session()) {
          <a routerLink="/cart" routerLinkActive="active">Sepet</a>
          <a routerLink="/orders" routerLinkActive="active">Siparişler</a>
          @if (auth.session()?.role === 'Admin') { <a routerLink="/admin" routerLinkActive="active">Yönetim</a> }
          <button class="secondary" (click)="logout()">Çıkış</button>
        } @else {
          <a routerLink="/auth/login" routerLinkActive="active">Giriş</a>
          <a class="button" routerLink="/auth/register">Kayıt ol</a>
        }
      </nav>
    </header>
    <main><router-outlet /></main>
    <footer>MiniShop</footer>
  `,
})
class App {
  readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  async logout() {
    await this.auth.logout();
    await this.router.navigateByUrl('/products');
  }
}

bootstrapApplication(App, {
  providers: [
    provideHttpClient(withInterceptors([jwtInterceptor, refreshInterceptor])),
    provideRouter([
      { path: '', pathMatch: 'full', redirectTo: 'products' },
      { path: 'products', loadChildren: () => import('./app/features/products').then(m => m.routes) },
      { path: 'auth/:mode', loadComponent: () => import('./app/features/auth').then(m => m.AuthPage) },
      { path: 'cart', canActivate: [authGuard], loadComponent: () => import('./app/features/cart').then(m => m.CartPage) },
      { path: 'orders', canActivate: [authGuard], loadComponent: () => import('./app/features/orders').then(m => m.OrdersPage) },
      { path: 'admin', canActivate: [adminGuard], loadComponent: () => import('./app/features/admin').then(m => m.AdminPage) },
      { path: '**', redirectTo: 'products' },
    ]),
  ],
}).catch(console.error);
