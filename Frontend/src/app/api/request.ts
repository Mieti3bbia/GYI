import type { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, inject, type WritableSignal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize, type Observable } from 'rxjs';

/** Bind a single in-flight action to its component's lifetime and busy flag. */
export function bindRequest(busy: WritableSignal<boolean>) {
  const destroyRef = inject(DestroyRef);
  return <T>(
    request: Observable<T>,
    observer: { next: (value: T) => void; error: (error: HttpErrorResponse) => void },
  ): void => {
    busy.set(true);
    request
      .pipe(
        takeUntilDestroyed(destroyRef),
        finalize(() => busy.set(false)),
      )
      .subscribe(observer);
  };
}
