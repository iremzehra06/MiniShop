import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink, Routes } from '@angular/router';
import { AuthService } from '../core/auth';
import { Category, Product, ShopApi, errorMessage } from '../core/shop';
import { money } from '../shared/display';

@Component({
  imports: [RouterLink],
  template: `
    <section class="hero">
      <h1>Ürünler</h1>
      <p>MiniShop kataloğunu keşfet.</p>
    </section>
    @if (loading()) { <p role="status">Katalog yükleniyor…</p> }
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (!loading() && !error()) {
      <div class="filters" aria-label="Kategoriler">
        <button [class.secondary]="category() !== null" (click)="category.set(null)">Tümü</button>
        @for (entry of categories(); track entry.id) {
          <button [class.secondary]="category() !== entry.id" (click)="category.set(entry.id)">{{ entry.name }}</button>
        }
      </div>
      <div class="grid">
        @for (product of products(); track product.id) {
          @if (!category() || category() === product.categoryId) {
            <article class="card product-card">
              <div class="product-mark" aria-hidden="true">{{ product.name.slice(0, 1).toLocaleUpperCase('tr') }}</div>
              <div>
                <h2><a [routerLink]="[product.id]">{{ product.name }}</a></h2>
                <p class="muted">{{ categoryName(product.categoryId) }}</p>
              </div>
              <div class="spread"><strong>{{ money(product.price) }}</strong><span>{{ product.stock ? 'Stokta' : 'Tükendi' }}</span></div>
            </article>
          }
        } @empty { <p>Katalogda henüz ürün yok.</p> }
      </div>
      @if (category() && products().length && !hasSelectedProducts()) { <p>Bu kategoride henüz ürün yok.</p> }
    }
  `,
})
class ProductList {
  private readonly api = inject(ShopApi);
  readonly money = money;
  readonly products = signal<Product[]>([]);
  readonly categories = signal<Category[]>([]);
  readonly category = signal<string | null>(null);
  readonly loading = signal(true);
  readonly error = signal('');

  constructor() {
    void Promise.all([this.api.products(), this.api.categories()]).then(([products, categories]) => {
      this.products.set(products);
      this.categories.set(categories);
    }).catch(error => this.error.set(errorMessage(error))).finally(() => this.loading.set(false));
  }
  categoryName(id: string) { return this.categories().find(category => category.id === id)?.name ?? ''; }
  hasSelectedProducts() { return this.products().some(product => product.categoryId === this.category()); }
}

@Component({
  imports: [RouterLink],
  template: `
    <a routerLink="/products">← Ürünlere dön</a>
    @if (loading()) { <p role="status">Ürün yükleniyor…</p> }
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (product(); as item) {
      <article class="card detail">
        <div class="product-mark" aria-hidden="true">{{ item.name.slice(0, 1).toLocaleUpperCase('tr') }}</div>
        <div>
          <h1>{{ item.name }}</h1>
          <p class="price">{{ money(item.price) }}</p>
          <p>Stok {{ item.stock }} adet</p>
          @if (auth.session()) {
            <button [disabled]="busy() || !item.stock" (click)="add(item)">Sepete ekle</button>
          } @else {
            <a class="button" routerLink="/auth/login" [queryParams]="{returnUrl: '/products/' + item.id}">Sepete eklemek için giriş yap</a>
          }
          @if (notice()) { <p role="status">{{ notice() }} <a routerLink="/cart">Sepeti aç</a></p> }
        </div>
      </article>
    }
  `,
})
class ProductDetail {
  private readonly api = inject(ShopApi);
  private readonly route = inject(ActivatedRoute);
  readonly auth = inject(AuthService);
  readonly money = money;
  readonly product = signal<Product | null>(null);
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  constructor() {
    void this.api.product(this.route.snapshot.paramMap.get('id')!).then(product => this.product.set(product))
      .catch(error => this.error.set(errorMessage(error))).finally(() => this.loading.set(false));
  }
  async add(product: Product) {
    this.busy.set(true);
    this.error.set('');
    this.notice.set('');
    try {
      const items = await this.api.cart();
      const quantity = (items[product.id] ?? 0) + 1;
      if (quantity > product.stock) {
        this.error.set('Sepetindeki miktar mevcut stoğa ulaştı.');
        return;
      }
      await this.api.quantity(product.id, quantity);
      this.notice.set('Sepete eklendi.');
    } catch (error) { this.error.set(errorMessage(error)); }
    finally { this.busy.set(false); }
  }
}
export const routes: Routes = [
  { path: '', component: ProductList },
  { path: ':id', component: ProductDetail },
];
