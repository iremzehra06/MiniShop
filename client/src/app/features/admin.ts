import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormGroup, FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Category, Product, Order, OrderStatus, ShopApi, errorMessage } from '../core/shop';
import { date, money, statusLabel } from '../shared/display';

@Component({
  imports: [ReactiveFormsModule],
  template: `
    <div class="spread"><h1>Mağaza yönetimi</h1><button class="secondary" (click)="dashboard()">Arka plan işleri</button></div>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (loading()) { <p role="status">Yönetim verileri yükleniyor…</p> }
    <div class="admin-grid">
      <section class="card">
        <h2>Kategoriler</h2>
        <form [formGroup]="categoryForm" (ngSubmit)="saveCategory()">
          <label>Kategori adı <input formControlName="name" maxlength="120" required></label>
          <div class="links"><button [disabled]="busy() || categoryForm.invalid">{{ categoryId() ? 'Güncelle' : 'Ekle' }}</button>
            @if (categoryId()) { <button type="button" class="secondary" (click)="editCategory()">Vazgeç</button> }
          </div>
        </form>
        @for (category of categories(); track category.id) {
          <div class="spread row"><strong>{{ category.name }}</strong>
            <div class="links"><button class="secondary" (click)="editCategory(category)">Düzenle</button>
              <button class="secondary" [disabled]="busy()" (click)="remove('categories', category.id)">Sil</button></div>
          </div>
        }
      </section>
      <section class="card">
        <h2>Ürünler</h2>
        <form [formGroup]="productForm" (ngSubmit)="saveProduct()">
          <label>Ürün adı <input formControlName="name" maxlength="160" required></label>
          <label>Kategori <select formControlName="categoryId" required><option value="">Seç</option>
            @for (category of categories(); track category.id) { <option [value]="category.id">{{ category.name }}</option> }
          </select></label>
          <div class="form-columns">
            <label>Fiyat (TL) <input formControlName="price" type="number" min="0.01" step="0.01" required></label>
            <label>Stok <input formControlName="stock" type="number" min="0" required></label>
          </div>
          <div class="links"><button [disabled]="busy() || productForm.invalid">{{ productId() ? 'Güncelle' : 'Ekle' }}</button>
            @if (productId()) { <button type="button" class="secondary" (click)="editProduct()">Vazgeç</button> }
          </div>
        </form>
        @for (product of products(); track product.id) {
          <div class="spread row"><div><strong>{{ product.name }}</strong><div class="muted">{{ money(product.price) }} · {{ product.stock }} adet</div></div>
            <div class="links"><button class="secondary" (click)="editProduct(product)">Düzenle</button>
              <button class="secondary" [disabled]="busy()" (click)="remove('products', product.id)">Sil</button></div>
          </div>
        }
      </section>
    </div>
    <section class="card">
      <h2>Siparişler</h2>
      @for (order of orders(); track order.id) {
        <div class="spread row">
          <div><strong>{{ date(order.createdAt) }} · {{ money(order.totalAmount) }}</strong>
            <div class="muted reference">{{ order.id }}</div>
          </div>
          <div class="links"><span class="status">{{ labels[order.status] }}</span>
            @if (order.stockProcessed && next[order.status]; as status) {
              <button [disabled]="busy()" (click)="run(update.bind(this, order, status))">{{ labels[status] }} olarak işaretle</button>
            }
          </div>
        </div>
      } @empty { @if (!loading()) { <p>Henüz sipariş yok.</p> } }
    </section>
  `,
})
export class AdminPage {
  private readonly api = inject(ShopApi);
  private readonly http = inject(HttpClient);
  readonly products = signal<Product[]>([]);
  readonly categories = signal<Category[]>([]);
  readonly orders = signal<Order[]>([]);
  readonly categoryId = signal<string | null>(null);
  readonly productId = signal<string | null>(null);
  readonly busy = signal(false);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly labels = statusLabel;
  readonly money = money;
  readonly date = date;
  readonly next: Partial<Record<OrderStatus, OrderStatus>> = { Pending: 'Paid', Paid: 'Shipped', Shipped: 'Delivered' };
  readonly categoryForm = new FormGroup({ name: new FormControl('', { nonNullable: true, validators: Validators.required }) });
  readonly productForm = new FormGroup({
    name: new FormControl('', { nonNullable: true, validators: Validators.required }),
    categoryId: new FormControl('', { nonNullable: true, validators: Validators.required }),
    price: new FormControl(0, { nonNullable: true, validators: [Validators.required, Validators.min(0.01)] }),
    stock: new FormControl(0, { nonNullable: true, validators: [Validators.required, Validators.min(0)] }),
  });
  constructor() {
    void this.load().catch(error => this.error.set(errorMessage(error))).finally(() => this.loading.set(false));
  }
  private async load() {
    const [products, categories, orders] = await Promise.all([this.api.products(), this.api.categories(), this.api.orders(true)]);
    this.products.set(products);
    this.categories.set(categories);
    this.orders.set(orders);
  }
  editCategory(category?: Category) {
    this.categoryId.set(category?.id ?? null);
    this.categoryForm.reset({ name: category?.name ?? '' });
  }
  editProduct(product?: Product) {
    this.productId.set(product?.id ?? null);
    this.productForm.reset(product ?? { name: '', categoryId: '', price: 0, stock: 0 });
  }
  saveCategory() {
    if (this.categoryForm.invalid) return;
    return this.run(async () => {
      await this.api.saveCategory(this.categoryId(), this.categoryForm.getRawValue().name);
      this.editCategory();
    });
  }
  saveProduct() {
    if (this.productForm.invalid) return;
    return this.run(async () => {
      await this.api.saveProduct(this.productId(), this.productForm.getRawValue());
      this.editProduct();
    });
  }
  remove(kind: 'products' | 'categories', id: string) {
    if (!window.confirm('Bu kaydı silmek istiyor musun?')) return;
    return this.run(() => this.api.remove(kind, id));
  }
  update(order: Order, status: OrderStatus) { return this.api.updateStatus(order, status); }
  async dashboard() {
    this.error.set('');
    try {
      await firstValueFrom(this.http.post('/api/admin/dashboard-session', {}));
      window.location.assign('/hangfire/');
    } catch (error) { this.error.set(errorMessage(error)); }
  }
  async run(action: () => Promise<unknown>) {
    this.busy.set(true);
    this.error.set('');
    try { await action(); await this.load(); }
    catch (error) { this.error.set(errorMessage(error)); }
    finally { this.busy.set(false); }
  }
}
