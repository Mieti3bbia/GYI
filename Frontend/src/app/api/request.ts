import type { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, inject, signal, type WritableSignal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize, type Observable, type Subscription } from 'rxjs';

interface ResponseHandler<T> {
  next: (value: T) => void;
  error: (error: HttpErrorResponse) => void;
}

/** Bind a single in-flight action to its component's lifetime and busy flag. */
export function bindRequest(busy: WritableSignal<boolean>) {
  const destroyRef = inject(DestroyRef);
  return <T>(request: Observable<T>, observer: ResponseHandler<T>): Subscription => {
    busy.set(true);
    return request
      .pipe(
        takeUntilDestroyed(destroyRef),
        finalize(() => busy.set(false)),
      )
      .subscribe(observer);
  };
}

/** One replaceable request per view or card. A new selection invalidates the previous response. */
export class LatestRequest {
  readonly busy = signal(false);
  private readonly send = bindRequest(this.busy);
  private current?: Subscription;

  start<T>(request: Observable<T>, observer: ResponseHandler<T>): void {
    this.cancel();
    this.current = this.send(request, observer);
  }

  cancel(): void {
    this.current?.unsubscribe();
    this.current = undefined;
  }
}
