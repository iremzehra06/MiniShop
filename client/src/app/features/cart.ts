import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Product, ShopApi, errorMessage } from '../core/shop';
import { money } from '../shared/display';

@Component({
  imports: [RouterLink],
  template: `
    <h1>Sepet</h1>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (loading()) { <p role="status">Sepet yükleniyor…</p> }
    @else {
      @if (rows().length) {
        <section class="card">
          @for (row of rows(); track row.id) {
            <div class="spread row">
              <div><strong>{{ row.product?.name ?? 'Artık satışta olmayan ürün' }}</strong>
                @if (row.product) { <div class="muted">{{ money(row.product.price) }}</div> }
              </div>
              <div class="links">
                <label>Miktar <input class="quantity" type="number" min="1" [max]="row.product?.stock ?? 1"
                  [disabled]="busy() || !row.product?.stock" [value]="row.quantity"
                  (change)="change(row.id, $any($event.target).valueAsNumber)"></label>
                <button class="secondary" [disabled]="busy()" (click)="change(row.id, 0)">Çıkar</button>
              </div>
            </div>
          }
          <div class="spread total"><strong>Toplam {{ money(total()) }}</strong>
            <button [disabled]="busy() || unavailable()" (click)="checkout()">Sipariş ver</button>
          </div>
          @if (unavailable()) { <p class="error">Sipariş vermeden önce stokta bulunmayan kalemleri güncelle.</p> }
        </section>
      } @else { <p>Sepetin boş. <a routerLink="/products">Ürünlere göz at</a></p> }
    }
  `,
})
export class CartPage {
  private readonly api = inject(ShopApi);
  private readonly router = inject(Router);
  readonly money = money;
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly cart = signal<Record<string, number>>({});
  private readonly products = signal<Product[]>([]);
  readonly rows = computed(() => Object.entries(this.cart()).map(([id, quantity]) =>
    ({ id, quantity, product: this.products().find(product => product.id === id) })));
  readonly total = computed(() => this.rows().reduce((total, row) => total + (row.product?.price ?? 0) * row.quantity, 0));
  readonly unavailable = computed(() => this.rows().some(row => !row.product || row.product.stock < row.quantity));

  constructor() {
    void Promise.all([this.api.cart(), this.api.products()]).then(([cart, products]) => {
      this.cart.set(cart);
      this.products.set(products);
    }).catch(error => this.error.set(errorMessage(error))).finally(() => this.loading.set(false));
  }

  async change(id: string, quantity: number) {
    if (!Number.isInteger(quantity) || quantity < 0) {
      this.error.set('Geçerli bir miktar gir.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      await this.api.quantity(id, quantity);
      this.cart.set(await this.api.cart());
    } catch (error) { this.error.set(errorMessage(error)); }
    finally { this.busy.set(false); }
  }

  async checkout() {
    this.busy.set(true);
    this.error.set('');
    try { await this.api.checkout(); await this.router.navigateByUrl('/orders'); }
    catch (error) { this.error.set(errorMessage(error)); }
    finally { this.busy.set(false); }
  }
}
