import type { ExperiencePricing } from '../api/itinerary';

export const euros = new Intl.NumberFormat('it-IT', { style: 'currency', currency: 'EUR' });

export function formatPrice(price: number): string {
  return price === 0 ? 'Gratuita' : euros.format(price);
}

export function experiencePrice({ pricingType, price }: ExperiencePricing): string {
  return pricingType === 'Free'
    ? 'Gratuita'
    : 'A pagamento · ' + euros.format(price) + ' a persona';
}

export function timestampFormatter(timeStyle: 'short' | 'medium') {
  const format = new Intl.DateTimeFormat('it-IT', { dateStyle: 'short', timeStyle });
  return (value: string) => format.format(Date.parse(value));
}

export const weekdays = [
  'Lunedì',
  'Martedì',
  'Mercoledì',
  'Giovedì',
  'Venerdì',
  'Sabato',
  'Domenica',
];

/** Empty terms mean unrestricted cancellation. Zero is a deadline at the start of the visit. */
export function cancellationText(
  hours: number | null | undefined,
  format: 'full' | 'short' = 'full',
): string {
  const short = format === 'short';
  if (hours == null) return short ? 'Sempre' : 'Cancellazione possibile in qualsiasi momento.';
  if (hours === 0)
    return short ? 'Fino all’inizio' : 'Cancellazione possibile fino all’inizio dell’esperienza.';
  return short
    ? hours + ' h prima'
    : `Cancellazione possibile fino a ${hours} ${hours === 1 ? 'ora' : 'ore'} prima dell’inizio.`;
}
