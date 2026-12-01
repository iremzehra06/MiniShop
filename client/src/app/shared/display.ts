import { OrderStatus } from '../core/shop';

export const money = (value: number) => new Intl.NumberFormat('tr-TR', { style: 'currency', currency: 'TRY' }).format(value);
export const date = (value: string) => new Intl.DateTimeFormat('tr-TR', { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(value));
export const statusLabel: Record<OrderStatus, string> = {
  Pending: 'Bekliyor', Paid: 'Ödendi', Shipped: 'Kargoda', Delivered: 'Teslim edildi', Cancelled: 'İptal edildi',
};
