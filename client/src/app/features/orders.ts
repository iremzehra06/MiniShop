import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Order, ShopApi, errorMessage } from '../core/shop';
import { date, money, statusLabel } from '../shared/display';

@Component({
  imports: [RouterLink],
  template: `
    <div class="spread"><h1>Siparişler</h1><button class="secondary" [disabled]="loading()" (click)="load()">Yenile</button></div>
    @if (loading()) { <p role="status">Siparişler yükleniyor…</p> }
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @for (order of orders(); track order.id) {
      <article class="card order">
        <div class="spread"><strong>{{ date(order.createdAt) }}</strong><span class="status">{{ labels[order.status] }}</span></div>
        <p class="muted reference">{{ order.id }}</p>
        @for (item of order.items; track $index) {
          <p><a [routerLink]="['/products', item.productId]">{{ names()[item.productId] ?? 'Ürün' }}</a>
            · {{ item.quantity }} × {{ money(item.unitPrice) }}</p>
        }
        <div class="spread total"><strong>{{ money(order.totalAmount) }}</strong>
          @if (!order.stockProcessed) { <span role="status">Stok kontrolü sürüyor.</span> }
        </div>
      </article>
    } @empty { @if (!loading() && !error()) { <p>Henüz siparişin yok.</p> } }
  `,
})
export class OrdersPage {
  private readonly api = inject(ShopApi);
  readonly orders = signal<Order[]>([]);
  readonly names = signal<Partial<Record<string, string>>>({});
  readonly loading = signal(false);
  readonly error = signal('');
  readonly labels = statusLabel;
  readonly date = date;
  readonly money = money;
  constructor() {
    void this.load();
    void this.api.products().then(products => this.names.set(Object.fromEntries(products.map(p => [p.id, p.name])))).catch(() => {});
  }
  async load() {
    this.loading.set(true);
    this.error.set('');
    try { this.orders.set(await this.api.orders()); }
    catch (error) { this.error.set(errorMessage(error)); }
    finally { this.loading.set(false); }
  }
}
