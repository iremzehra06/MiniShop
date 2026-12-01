import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../core/auth';
import { errorMessage } from '../core/shop';

const titles: Record<string, string> = {
  login: 'Giriş yap', register: 'Hesap oluştur', forgot: 'Şifremi unuttum',
  reset: 'Yeni şifre oluştur', confirm: 'E-postanı doğrula',
};

@Component({
  imports: [RouterLink, ReactiveFormsModule],
  template: `
    <section class="card auth-panel">
      <h1>{{ title() }}</h1>
      @if (message()) { <p role="status">{{ message() }}</p><a routerLink="/auth/login">Giriş sayfası</a> }
      @else {
        <form [formGroup]="form" (ngSubmit)="submit()">
          @if (mode() !== 'confirm' && mode() !== 'reset') {
            <label>E-posta <input formControlName="email" type="email" autocomplete="email" required></label>
          }
          @if (mode() !== 'forgot' && mode() !== 'register') {
            <label>Şifre <input formControlName="password" type="password" [attr.autocomplete]="mode() === 'login' ? 'current-password' : 'new-password'" required></label>
            @if (mode() !== 'login') { <small>En az 10 karakter.</small> }
          }
          @if (mode() === 'confirm') { <p>Hesabını etkinleştirmek için şifreni belirle.</p> }
          @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
          <button [disabled]="busy()">{{ busy() ? 'Gönderiliyor…' : title() }}</button>
        </form>
        <div class="links">
          @if (mode() === 'login') {
            <a routerLink="/auth/register">Hesap oluştur</a>
            <a routerLink="/auth/forgot">Şifremi unuttum</a>
          } @else { <a routerLink="/auth/login">Giriş yap</a> }
        </div>
      }
    </section>
  `,
})
export class AuthPage {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly params = toSignal(this.route.paramMap, { requireSync: true });
  readonly mode = computed(() => {
    const mode = this.params().get('mode') ?? 'login';
    return Object.hasOwn(titles, mode) ? mode : 'login';
  });
  readonly title = computed(() => titles[this.mode()]);
  readonly form = new FormGroup({
    email: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.email] }),
    password: new FormControl('', { nonNullable: true }),
  });
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');

  constructor() {
    this.route.paramMap.subscribe(() => {
      this.form.reset();
      this.message.set('');
      this.error.set('');
    });
  }

  async submit() {
    const { email, password } = this.form.getRawValue();
    const mode = this.mode();
    const token = this.route.snapshot.queryParamMap.get('token');
    this.error.set('');
    if (['login', 'register', 'forgot'].includes(mode) && this.form.controls.email.invalid) {
      this.error.set('Geçerli bir e-posta adresi gir.');
      return;
    }
    if ((mode === 'login' && !password) || (['confirm', 'reset'].includes(mode) && (password.length < 10 || password.length > 128))) {
      this.error.set('Şifreni kontrol et.');
      return;
    }
    if (['confirm', 'reset'].includes(mode) && !token) {
      this.error.set('Bağlantıda doğrulama kodu bulunamadı.');
      return;
    }
    this.busy.set(true);
    try {
      if (mode === 'login') {
        await this.auth.login(email, password);
        const target = this.route.snapshot.queryParamMap.get('returnUrl') ?? '';
        await this.router.navigateByUrl(/^\/(products|cart|orders|admin)([/?#]|$)/.test(target) ? target : '/products');
        return;
      }
      const body = ['register', 'forgot'].includes(mode) ? { email } : { token, password };
      await firstValueFrom(this.http.post('/api/auth/' + mode, body));
      this.message.set(mode === 'confirm' ? 'E-posta adresin doğrulandı.'
        : mode === 'reset' ? 'Şifren güncellendi.' : 'Devam etmek için e-posta kutunu kontrol et.');
    } catch (error) { this.error.set(errorMessage(error)); }
    finally { this.busy.set(false); }
  }
}
