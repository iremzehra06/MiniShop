import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface Category { id: string; name: string; }
export interface Product { id: string; name: string; price: number; stock: number; categoryId: string; }
export interface OrderItem { productId: string; quantity: number; unitPrice: number; }
export interface Order {
  id: string; userId: string; totalAmount: number; status: OrderStatus;
  createdAt: string; items: OrderItem[]; stockProcessed: boolean;
}
export type OrderStatus = 'Pending' | 'Paid' | 'Shipped' | 'Delivered' | 'Cancelled';

@Injectable({ providedIn: 'root' })
export class ShopApi {
  private readonly http = inject(HttpClient);
  products() { return firstValueFrom(this.http.get<Product[]>('/api/products')); }
  product(id: string) { return firstValueFrom(this.http.get<Product>('/api/products/' + id)); }
  categories() { return firstValueFrom(this.http.get<Category[]>('/api/categories')); }
  cart() { return firstValueFrom(this.http.get<Record<string, number>>('/api/cart')); }
  quantity(id: string, quantity: number) { return firstValueFrom(this.http.put('/api/cart/' + id, { quantity })); }
  checkout() { return firstValueFrom(this.http.post<Order>('/api/orders', {})); }
  orders(admin = false) { return firstValueFrom(this.http.get<Order[]>(admin ? '/api/orders/all' : '/api/orders')); }
  updateStatus(order: Order, status: OrderStatus) {
    return firstValueFrom(this.http.put('/api/orders/' + order.id + '/status', { status }));
  }
  saveProduct(id: string | null, value: Omit<Product, 'id'>) { return this.save('products', id, value); }
  saveCategory(id: string | null, name: string) { return this.save('categories', id, { name }); }
  remove(kind: 'products' | 'categories', id: string) { return firstValueFrom(this.http.delete('/api/' + kind + '/' + id)); }
  private save(kind: string, id: string | null, value: unknown) {
    return firstValueFrom(id ? this.http.put('/api/' + kind + '/' + id, value) : this.http.post('/api/' + kind, value));
  }
}

export function errorMessage(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 401) return 'Giriş bilgilerini veya e-posta doğrulamanı kontrol et.';
    if (error.status === 403) return 'Bu işlem için yetkin yok.';
    if (error.status === 404) return 'Kayıt bulunamadı.';
    if (error.status === 429) return 'Çok fazla deneme. Bir dakika sonra tekrar dene.';
    if (typeof error.error?.detail === 'string') return error.error.detail;
    if (error.status === 400) return 'Girdiğin bilgileri kontrol edip tekrar dene.';
  }
  return 'İşlem tamamlanamadı. Tekrar dene.';
}
