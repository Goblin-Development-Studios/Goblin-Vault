import test from "node:test";
import assert from "node:assert/strict";
import sharp from "sharp";
import { thumbnailFor } from "./thumbnail.js";

test("announcement previews are bounded JPEGs, stripped of metadata", async () => {
  const source = sharp({create:{width:360,height:800,channels:3,background:"#206347"}});
  for (const format of ["png","jpeg"]) {
    const picture = await source.clone().withMetadata().toFormat(format).toBuffer();
    const preview = Buffer.from(await thumbnailFor(picture),"base64");
    assert.ok(preview.length <= 4096);
    const data = await sharp(preview).metadata();
    assert.equal(data.format,"jpeg");
    assert.equal(data.width,144);
    assert.equal(data.height,108);
    assert.equal(data.exif,undefined);
  }
  await assert.rejects(thumbnailFor(Buffer.from("invalid")));
});
