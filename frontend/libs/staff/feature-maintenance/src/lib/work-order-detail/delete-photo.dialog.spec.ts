import { TestBed } from '@angular/core/testing';
import { Api } from '@hos/shared/api-client';
import { MAT_DIALOG_DATA, MatDialogRef } from '@hos/shared/ui';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { vi } from 'vitest';
import { DeletePhotoDialog, type DeletePhotoData } from './delete-photo.dialog';

const data: DeletePhotoData = { workOrderId: 'w-1', photoId: 'p-1', photoUrl: '/api/files?key=k', number: 1 };

describe('DeletePhotoDialog', () => {
  function render() {
    const invoke = vi.fn().mockResolvedValue(undefined);
    const close = vi.fn();
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: { en: {} },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [
        { provide: Api, useValue: { invoke } },
        { provide: MatDialogRef, useValue: { close } },
        { provide: MAT_DIALOG_DATA, useValue: data },
      ],
    });
    const fixture = TestBed.createComponent(DeletePhotoDialog);
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    const reason = element.querySelector<HTMLInputElement>('[data-testid="delete-photo-reason"]') as HTMLInputElement;
    const submit = async (text: string) => {
      reason.value = text;
      reason.dispatchEvent(new Event('input'));
      element.querySelector<HTMLButtonElement>('[data-testid="delete-photo-confirm"]')?.click();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { invoke, close, submit };
  }

  it('a_blank_reason_is_refused_and_nothing_is_sent', async () => {
    const { invoke, close, submit } = render();

    await submit('   ');

    expect(invoke).not.toHaveBeenCalled();
    expect(close).not.toHaveBeenCalled();
  });

  it('the_reason_is_sent_trimmed_and_the_dialog_closes_once_the_photo_is_gone', async () => {
    const { invoke, close, submit } = render();

    await submit('  Shows a guest  ');

    expect(invoke).toHaveBeenCalledWith(expect.any(Function), {
      id: 'w-1',
      photoId: 'p-1',
      body: { reason: 'Shows a guest' },
    });
    expect(close).toHaveBeenCalledWith(true);
  });
});
