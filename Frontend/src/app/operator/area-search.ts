import {
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { catchError, of, startWith, switchMap, timer } from 'rxjs';
import type { ActivityArea, Opportunity, OpportunitySegment } from '../api/itinerary';
import { EconomicStopsApi } from '../api/economic-stops-api';
import { AreaMap } from '../map/area-map';
import { UiIcon } from '../ui/ui-icon';
import { InboxState } from './inbox-state';

export interface OpportunityChoice {
  id: string;
  segment: OpportunitySegment;
}

const defaultArea: ActivityArea = { latitude: 43.45, longitude: 13.35, radiusKm: 25 };
const distance = new Intl.NumberFormat('it-IT', { maximumFractionDigits: 2 });

@Component({
  selector: 'app-area-search',
  imports: [ReactiveFormsModule, AreaMap, UiIcon],
  templateUrl: './area-search.html',
  styleUrl: './area-search.css',
})
export class AreaSearch implements OnInit {
  readonly initial = input.required<ActivityArea | null>();
  readonly composeDisabled = input.required<boolean>();
  readonly chosen = output<OpportunityChoice>();
  protected readonly state = inject(InboxState);
  private readonly api = inject(EconomicStopsApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly builder = inject(FormBuilder).nonNullable;
  protected readonly form = this.builder.group({
    latitude: [
      defaultArea.latitude,
      [Validators.required, Validators.min(-90), Validators.max(90)],
    ],
    longitude: [
      defaultArea.longitude,
      [Validators.required, Validators.min(-180), Validators.max(180)],
    ],
    radiusKm: [defaultArea.radiusKm, [Validators.required, Validators.min(Number.MIN_VALUE)]],
  });
  protected readonly area = signal(defaultArea);
  protected readonly results = signal<Opportunity[]>([]);
  protected readonly segments = computed(() => this.results().flatMap((item) => item.segments));
  protected readonly highlighted = signal<OpportunitySegment | null>(null);
  protected readonly status = signal<'invalid' | 'searching' | 'ready' | 'failed'>('searching');
  protected readonly saved = computed(() => {
    const current = this.area(),
      saved = this.initial();
    return (
      saved &&
      current.latitude === saved.latitude &&
      current.longitude === saved.longitude &&
      current.radiusKm === saved.radiusKm
    );
  });
  protected readonly distance = distance;
  protected readonly locating = signal(false);
  protected readonly locationError = signal(false);

  ngOnInit() {
    const initial = this.initial() ?? defaultArea;
    this.form.setValue(initial);
    // Switching immediately cancels stale searches while the user moves the circle.
    this.form.valueChanges
      .pipe(
        startWith(initial),
        switchMap(() => {
          this.results.set([]);
          this.highlighted.set(null);
          if (this.form.invalid) {
            this.status.set('invalid');
            return of(null);
          }
          const area = this.form.getRawValue();
          this.area.set(area);
          this.status.set('searching');
          return timer(300).pipe(
            switchMap(() => this.api.findOpportunities(area)),
            catchError(() => {
              this.status.set('failed');
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((results) => {
        if (results) {
          this.results.set(results);
          this.status.set('ready');
        }
      });
  }

  protected locate() {
    this.locationError.set(false);
    if (!navigator.geolocation) {
      this.locationError.set(true);
      return;
    }
    this.locating.set(true);
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => {
        if (this.destroyRef.destroyed) return;
        this.locating.set(false);
        this.form.patchValue({
          latitude: +coords.latitude.toFixed(6),
          longitude: +coords.longitude.toFixed(6),
        });
      },
      () => {
        this.locating.set(false);
        this.locationError.set(true);
      },
      { timeout: 10000 },
    );
  }
}
