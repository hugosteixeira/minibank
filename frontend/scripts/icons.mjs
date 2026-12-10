import { fileURLToPath } from "node:url";
import sharp from "sharp";

// Next installs sharp for standalone image processing.
const publicFile = (name) => fileURLToPath(new URL(`../public/${name}`, import.meta.url));

for (const [name, size] of [["icon-192.png", 192], ["icon-512.png", 512], ["icon-maskable.png", 512]]) {
  // The mark fits within the maskable icon's central safe circle.
  await sharp(publicFile("icon.svg")).resize(size, size).png().toFile(publicFile(name));
}
