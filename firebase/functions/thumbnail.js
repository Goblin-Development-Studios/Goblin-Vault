// Publisher only. Sharp is a development dependency and never runs on a phone
// or in a cloud request. Do not copy EXIF or location metadata to the preview.
import sharp from "sharp";

export async function thumbnailFor(bytes) {
  for (const width of [144, 96, 64]) {
    const jpeg = await sharp(bytes,{limitInputPixels:32_000_000})
      .rotate().resize(width,width * 3 / 4,{ fit:"cover", position:"centre" })
      .flatten({background:"#ffffff"}).jpeg({quality:72}).toBuffer();
    if (jpeg.length <= 4096) return jpeg.toString("base64");
  }
  return null;
}
