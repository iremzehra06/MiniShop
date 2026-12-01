import { describe, expect, it } from 'vitest';
import { money, statusLabel } from './display';

describe('shop display', () => {
  it('shows lira prices and Turkish order statuses', () => {
    expect(money(1234.5)).toContain('1.234,50');
    expect(money(1)).toContain('₺');
    expect(statusLabel.Delivered).toBe('Teslim edildi');
  });
});
