import { shrinkDrawing } from './one-and-only-drawing';

/** The pixel size of a picture once the browser has decoded it. */
function sizeOf(url: string): Promise<{ width: number; height: number }> {
  return new Promise(resolve => {
    const img = new Image();
    img.onload = () => resolve({ width: img.naturalWidth, height: img.naturalHeight });
    img.src = url;
  });
}

function canvasUrl(width: number, height: number): string {
  const canvas = document.createElement('canvas');
  canvas.width = width;
  canvas.height = height;
  canvas.getContext('2d')!.fillRect(0, 0, 4, 4);
  return canvas.toDataURL('image/png');
}

describe('shrinkDrawing', () => {
  it('scales the longest side down to the limit and keeps the proportions', async () => {
    const small = await shrinkDrawing(canvasUrl(600, 300), 200);
    expect(small.startsWith('data:image/png;base64,')).toBeTrue();
    expect(await sizeOf(small)).toEqual({ width: 200, height: 100 });
  });

  it('never scales a small drawing up', async () => {
    expect(await sizeOf(await shrinkDrawing(canvasUrl(50, 40), 200))).toEqual({ width: 50, height: 40 });
  });

  it('rejects something that is not a picture', async () => {
    await expectAsync(shrinkDrawing('not a picture')).toBeRejected();
  });
});
