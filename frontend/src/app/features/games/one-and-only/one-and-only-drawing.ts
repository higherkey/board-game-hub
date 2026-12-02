import { DRAWING_SIDE } from './one-and-only.models';

/**
 * Shrinks a clue drawing to fit the server's frame limit. A phone canvas is full width; a clue only needs
 * a small picture, so the longest side is scaled down onto white paper. Never scales up.
 */
export function shrinkDrawing(dataUrl: string, side = DRAWING_SIDE): Promise<string> {
  return new Promise((resolve, reject) => {
    const img = new Image();
    img.onload = () => {
      const longest = Math.max(img.naturalWidth, img.naturalHeight, 1);
      const scale = Math.min(1, side / longest);
      const canvas = document.createElement('canvas');
      canvas.width = Math.max(1, Math.round(img.naturalWidth * scale));
      canvas.height = Math.max(1, Math.round(img.naturalHeight * scale));
      const ctx = canvas.getContext('2d');
      if (!ctx) {
        reject(new Error('Canvas is not available'));
        return;
      }
      ctx.fillStyle = '#ffffff';
      ctx.fillRect(0, 0, canvas.width, canvas.height);
      ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
      resolve(canvas.toDataURL('image/png'));
    };
    img.onerror = () => reject(new Error('The drawing did not load'));
    img.src = dataUrl;
  });
}
