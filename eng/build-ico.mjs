#!/usr/bin/env node
/**
 * Redbrim Multi-Frame Windows ICO & DPI PNG Builder (Zero npm dependencies)
 *
 * Source of truth:
 *   - assets/brand/redbrim-tray.svg -> 16, 20, 24, 32 px (DIB 32-bit BGRA + AND mask for 100% Win32/Shell_NotifyIcon compat)
 *   - assets/brand/redbrim-icon.svg -> 40, 48, 64, 96, 128, 256 px (PNG frames; 256 encoded as 0x00 per ICO spec)
 *
 * Outputs:
 *   - assets/brand/Redbrim.ico      (10 frames: 16..256)
 *   - assets/brand/RedbrimTray.ico  (4 frames: 16, 20, 24, 32)
 *   - assets/brand/png/redbrim-{size}.png
 *   - assets/brand/icon-manifest.json
 *
 * Usage:
 *   node eng/build-ico.mjs
 *   node eng/build-ico.mjs --verify-only
 */

import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import net from 'node:net';
import http from 'node:http';
import zlib from 'node:zlib';
import crypto from 'node:crypto';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const REPO_ROOT = path.resolve(__dirname, '..');
const BRAND_DIR = path.join(REPO_ROOT, 'assets', 'brand');
const PNG_DIR = path.join(BRAND_DIR, 'png');
const ICON_SVG_PATH = path.join(BRAND_DIR, 'redbrim-icon.svg');
const TRAY_SVG_PATH = path.join(BRAND_DIR, 'redbrim-tray.svg');
const MAIN_ICO_PATH = path.join(BRAND_DIR, 'Redbrim.ico');
const TRAY_ICO_PATH = path.join(BRAND_DIR, 'RedbrimTray.ico');
const MANIFEST_PATH = path.join(BRAND_DIR, 'icon-manifest.json');

const TRAY_SIZES = [16, 20, 24, 32];
const HERO_SIZES = [40, 48, 64, 96, 128, 256];
const ALL_SPECS = [
  ...TRAY_SIZES.map((size) => ({ size, source: 'tray', encoding: 'dib32' })),
  ...HERO_SIZES.map((size) => ({ size, source: 'icon', encoding: 'png' })),
];

const PNG_SIG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

function sha256(buf) {
  return crypto.createHash('sha256').update(buf).digest('hex');
}

function findChromium() {
  const envPath = process.env.REDBRIM_CHROMIUM || process.env.CHROME_PATH;
  const candidates = [
    envPath,
    path.join(process.env.LOCALAPPDATA || '', 'ms-playwright', 'chromium-1228', 'chrome-win64', 'chrome.exe'),
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
  ].filter(Boolean);

  // Also scan any ms-playwright chromium-* folder if exact build number differs
  const pwRoot = path.join(process.env.LOCALAPPDATA || '', 'ms-playwright');
  if (fs.existsSync(pwRoot)) {
    for (const entry of fs.readdirSync(pwRoot)) {
      if (entry.startsWith('chromium-')) {
        candidates.push(path.join(pwRoot, entry, 'chrome-win64', 'chrome.exe'));
      }
    }
  }

  for (const c of candidates) {
    if (fs.existsSync(c)) return c;
  }
  throw new Error('Chromium/Chrome/Edge not found. Set REDBRIM_CHROMIUM env var.');
}

function getFreePort() {
  return new Promise((resolve, reject) => {
    const srv = net.createServer();
    srv.unref();
    srv.on('error', reject);
    srv.listen(0, '127.0.0.1', () => {
      const { port } = srv.address();
      srv.close(() => resolve(port));
    });
  });
}

// =========================================================================
// Pure-Node Bit-Exact PNG Decoder (RGBA8 / RGB8, all 5 scanline filters)
// =========================================================================
function paethPredictor(a, b, c) {
  const p = a + b - c;
  const pa = Math.abs(p - a);
  const pb = Math.abs(p - b);
  const pc = Math.abs(p - c);
  if (pa <= pb && pa <= pc) return a;
  if (pb <= pc) return b;
  return c;
}

function decodePngRgba(pngBuf) {
  if (pngBuf.length < 33 || !pngBuf.subarray(0, 8).equals(PNG_SIG)) {
    throw new Error('Invalid PNG signature');
  }
  let offset = 8;
  let width = 0;
  let height = 0;
  let bitDepth = 0;
  let colorType = 0;
  let interlace = 0;
  const idatChunks = [];

  while (offset + 12 <= pngBuf.length) {
    const len = pngBuf.readUInt32BE(offset);
    const type = pngBuf.subarray(offset + 4, offset + 8).toString('ascii');
    const data = pngBuf.subarray(offset + 8, offset + 8 + len);
    offset += 12 + len;

    if (type === 'IHDR') {
      width = data.readUInt32BE(0);
      height = data.readUInt32BE(4);
      bitDepth = data[8];
      colorType = data[9];
      interlace = data[12];
    } else if (type === 'IDAT') {
      idatChunks.push(data);
    } else if (type === 'IEND') {
      break;
    }
  }

  if (bitDepth !== 8 || (colorType !== 6 && colorType !== 2) || interlace !== 0) {
    throw new Error(`Unsupported PNG format: bitDepth=${bitDepth}, colorType=${colorType}, interlace=${interlace}`);
  }

  const bpp = colorType === 6 ? 4 : 3;
  const stride = width * bpp;
  const raw = zlib.inflateSync(Buffer.concat(idatChunks));
  const recon = Buffer.alloc(height * stride);

  let inPos = 0;
  for (let y = 0; y < height; y++) {
    const filter = raw[inPos++];
    const rowStart = y * stride;
    const prevRowStart = (y - 1) * stride;

    for (let x = 0; x < stride; x++) {
      const byte = raw[inPos++];
      const a = x >= bpp ? recon[rowStart + x - bpp] : 0;
      const b = y > 0 ? recon[prevRowStart + x] : 0;
      const c = y > 0 && x >= bpp ? recon[prevRowStart + x - bpp] : 0;

      let val;
      if (filter === 0) val = byte;
      else if (filter === 1) val = (byte + a) & 0xff;
      else if (filter === 2) val = (byte + b) & 0xff;
      else if (filter === 3) val = (byte + ((a + b) >> 1)) & 0xff;
      else if (filter === 4) val = (byte + paethPredictor(a, b, c)) & 0xff;
      else throw new Error(`Unknown PNG filter type: ${filter}`);

      recon[rowStart + x] = val;
    }
  }

  const rgba = Buffer.alloc(width * height * 4);
  if (colorType === 6) {
    recon.copy(rgba);
  } else {
    for (let i = 0, j = 0; i < recon.length; i += 3, j += 4) {
      rgba[j] = recon[i];
      rgba[j + 1] = recon[i + 1];
      rgba[j + 2] = recon[i + 2];
      rgba[j + 3] = 255;
    }
  }
  return { width, height, bitDepth, colorType, rgba };
}

function analyzeRgba(width, height, rgba) {
  let transparentCount = 0;
  let semiTransparentCount = 0;
  let opaqueCount = 0;
  let minX = width, minY = height, maxX = -1, maxY = -1;

  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const a = rgba[(y * width + x) * 4 + 3];
      if (a === 0) {
        transparentCount++;
      } else {
        if (a < 255) semiTransparentCount++;
        else opaqueCount++;
        if (x < minX) minX = x;
        if (x > maxX) maxX = x;
        if (y < minY) minY = y;
        if (y > maxY) maxY = y;
      }
    }
  }

  const total = width * height;
  return {
    totalPixels: total,
    transparentPixels: transparentCount,
    semiTransparentPixels: semiTransparentCount,
    opaquePixels: opaqueCount,
    transparentRatio: Number((transparentCount / total).toFixed(4)),
    bounds: maxX >= 0 ? { minX, minY, maxX, maxY } : null,
  };
}

// =========================================================================
// Win32 32-bit BI_RGB DIB + 1-bit AND Mask Encoder (100% Legacy + Win11)
// =========================================================================
function encodeDib32Frame(width, height, rgba) {
  const headerSize = 40;
  const xorSize = width * height * 4;
  const andRowStride = Math.ceil(width / 32) * 4;
  const andSize = andRowStride * height;
  const buf = Buffer.alloc(headerSize + xorSize + andSize);

  // BITMAPINFOHEADER
  buf.writeUInt32LE(headerSize, 0);
  buf.writeInt32LE(width, 4);
  buf.writeInt32LE(height * 2, 8); // XOR + AND combined height
  buf.writeUInt16LE(1, 12);        // biPlanes
  buf.writeUInt16LE(32, 14);       // biBitCount
  buf.writeUInt32LE(0, 16);        // BI_RGB
  buf.writeUInt32LE(xorSize + andSize, 20);

  // XOR bitmap: bottom-up BGRA; zero RGB when alpha == 0 for clean legacy fallback
  let xorOff = headerSize;
  for (let y = height - 1; y >= 0; y--) {
    for (let x = 0; x < width; x++) {
      const src = (y * width + x) * 4;
      const a = rgba[src + 3];
      if (a === 0) {
        buf[xorOff++] = 0;
        buf[xorOff++] = 0;
        buf[xorOff++] = 0;
        buf[xorOff++] = 0;
      } else {
        buf[xorOff++] = rgba[src + 2]; // B
        buf[xorOff++] = rgba[src + 1]; // G
        buf[xorOff++] = rgba[src];     // R
        buf[xorOff++] = a;             // A
      }
    }
  }

  // AND mask: bottom-up 1bpp, bit=1 where transparent (alpha === 0)
  const andBase = headerSize + xorSize;
  for (let row = 0; row < height; row++) {
    const y = height - 1 - row;
    const rowOff = andBase + row * andRowStride;
    for (let x = 0; x < width; x++) {
      const a = rgba[(y * width + x) * 4 + 3];
      if (a === 0) {
        buf[rowOff + (x >> 3)] |= 0x80 >> (x & 7);
      }
    }
  }
  return buf;
}

// =========================================================================
// Multi-Frame ICO Packer & Independent Binary Verifier
// =========================================================================
function packIco(frames) {
  const headerSize = 6;
  const dirEntrySize = 16;
  let dataOffset = headerSize + frames.length * dirEntrySize;

  const header = Buffer.alloc(headerSize);
  header.writeUInt16LE(0, 0);             // idReserved
  header.writeUInt16LE(1, 2);             // idType = ICON
  header.writeUInt16LE(frames.length, 4); // idCount

  const entries = [];
  const payloads = [];
  const tableMeta = [];

  for (const frame of frames) {
    const entry = Buffer.alloc(dirEntrySize);
    const dimByte = frame.size >= 256 ? 0 : frame.size;
    entry.writeUInt8(dimByte, 0);                // bWidth (256 => 0)
    entry.writeUInt8(dimByte, 1);                // bHeight (256 => 0)
    entry.writeUInt8(0, 2);                      // bColorCount
    entry.writeUInt8(0, 3);                      // bReserved
    entry.writeUInt16LE(1, 4);                   // wPlanes
    entry.writeUInt16LE(32, 6);                  // wBitCount
    entry.writeUInt32LE(frame.payload.length, 8);// dwBytesInRes
    entry.writeUInt32LE(dataOffset, 12);         // dwImageOffset

    entries.push(entry);
    payloads.push(frame.payload);
    tableMeta.push({
      size: frame.size,
      source: frame.source,
      encoding: frame.encoding,
      bytes: frame.payload.length,
      offset: dataOffset,
    });
    dataOffset += frame.payload.length;
  }

  return {
    buffer: Buffer.concat([header, ...entries, ...payloads]),
    frames: tableMeta,
  };
}

function verifyIcoFile(icoPath, expectedSizes) {
  const buf = fs.readFileSync(icoPath);
  if (buf.length < 6) throw new Error(`${icoPath}: file too small`);
  const reserved = buf.readUInt16LE(0);
  const type = buf.readUInt16LE(2);
  const count = buf.readUInt16LE(4);

  if (reserved !== 0 || type !== 1) {
    throw new Error(`${icoPath}: invalid ICONDIR header (${reserved}, ${type})`);
  }
  if (count !== expectedSizes.length) {
    throw new Error(`${icoPath}: expected ${expectedSizes.length} frames, found ${count}`);
  }

  const parsed = [];
  let expectedOffset = 6 + count * 16;

  for (let i = 0; i < count; i++) {
    const off = 6 + i * 16;
    const rawW = buf.readUInt8(off);
    const rawH = buf.readUInt8(off + 1);
    const planes = buf.readUInt16LE(off + 4);
    const bpp = buf.readUInt16LE(off + 6);
    const bytes = buf.readUInt32LE(off + 8);
    const imgOffset = buf.readUInt32LE(off + 12);

    const w = rawW === 0 ? 256 : rawW;
    const h = rawH === 0 ? 256 : rawH;
    const exp = expectedSizes[i];

    if (w !== exp || h !== exp) {
      throw new Error(`${icoPath} frame[${i}]: expected ${exp}x${exp}, got ${w}x${h} (raw=${rawW})`);
    }
    if (exp === 256 && (rawW !== 0 || rawH !== 0)) {
      throw new Error(`${icoPath} frame[${i}]: 256px frame must encode dimension byte as 0`);
    }
    if (bpp !== 32 || planes !== 1) {
      throw new Error(`${icoPath} frame[${i}]: expected 32bpp/1plane, got ${bpp}/${planes}`);
    }
    if (imgOffset !== expectedOffset || imgOffset + bytes > buf.length) {
      throw new Error(`${icoPath} frame[${i}]: bad offset/size (${imgOffset}+${bytes} vs ${expectedOffset}/${buf.length})`);
    }
    expectedOffset += bytes;

    const payload = buf.subarray(imgOffset, imgOffset + bytes);
    let encoding;
    let stats;

    if (payload.subarray(0, 8).equals(PNG_SIG)) {
      encoding = 'png';
      const dec = decodePngRgba(payload);
      if (dec.width !== exp || dec.height !== exp || dec.colorType !== 6) {
        throw new Error(`${icoPath} frame[${i}]: PNG payload mismatch ${dec.width}x${dec.height} ct=${dec.colorType}`);
      }
      stats = analyzeRgba(dec.width, dec.height, dec.rgba);
    } else {
      encoding = 'dib32';
      const biSize = payload.readUInt32LE(0);
      const biW = payload.readInt32LE(4);
      const biH = payload.readInt32LE(8);
      const biBpp = payload.readUInt16LE(14);
      const biComp = payload.readUInt32LE(16);
      if (biSize !== 40 || biW !== exp || biH !== exp * 2 || biBpp !== 32 || biComp !== 0) {
        throw new Error(`${icoPath} frame[${i}]: invalid DIB header`);
      }
      // Convert bottom-up BGRA back to top-down RGBA for pixel audit
      const rgba = Buffer.alloc(exp * exp * 4);
      for (let y = 0; y < exp; y++) {
        const srcRow = 40 + (exp - 1 - y) * exp * 4;
        for (let x = 0; x < exp; x++) {
          const s = srcRow + x * 4;
          const d = (y * exp + x) * 4;
          rgba[d] = payload[s + 2];
          rgba[d + 1] = payload[s + 1];
          rgba[d + 2] = payload[s];
          rgba[d + 3] = payload[s + 3];
        }
      }
      stats = analyzeRgba(exp, exp, rgba);
    }

    if (stats.opaquePixels === 0 || stats.transparentPixels === 0) {
      throw new Error(`${icoPath} frame[${i}] (${exp}px): invalid alpha balance (opaque=${stats.opaquePixels}, transparent=${stats.transparentPixels})`);
    }

    parsed.push({
      size: exp,
      encoding,
      bytes,
      offset: imgOffset,
      transparentRatio: stats.transparentRatio,
      bounds: stats.bounds,
    });
  }

  if (expectedOffset !== buf.length) {
    throw new Error(`${icoPath}: trailing bytes detected (${expectedOffset} vs ${buf.length})`);
  }

  return { file: path.basename(icoPath), totalBytes: buf.length, frameCount: count, frames: parsed };
}

// =========================================================================
// Transparent Headless Chromium CDP Rasterizer
// =========================================================================
async function rasterizeAllFrames(iconSvg, traySvg) {
  const chromium = findChromium();
  const port = await getFreePort();
  const tmpProfile = fs.mkdtempSync(path.join(os.tmpdir(), 'redbrim-ico-cdp-'));

  const child = spawn(chromium, [
    '--headless=new',
    '--disable-gpu',
    '--no-sandbox',
    '--disable-extensions',
    '--hide-scrollbars',
    `--remote-debugging-port=${port}`,
    `--user-data-dir=${tmpProfile}`,
    'about:blank',
  ], { stdio: 'ignore' });

  const waitTargets = async () => {
    for (let i = 0; i < 50; i++) {
      try {
        return await new Promise((res, rej) => {
          http.get(`http://127.0.0.1:${port}/json/list`, (r) => {
            let d = '';
            r.on('data', (c) => (d += c));
            r.on('end', () => res(JSON.parse(d)));
          }).on('error', rej);
        });
      } catch {
        await new Promise((r) => setTimeout(r, 120));
      }
    }
    throw new Error('Timed out waiting for headless Chromium CDP');
  };

  const results = [];
  let ws = null;

  try {
    const targets = await waitTargets();
    const pageTarget = targets.find((t) => t.type === 'page') || targets[0];
    ws = new WebSocket(pageTarget.webSocketDebuggerUrl);
    await new Promise((res, rej) => {
      ws.onopen = res;
      ws.onerror = rej;
    });

    let seq = 0;
    const pending = new Map();
    ws.onmessage = (ev) => {
      const msg = JSON.parse(ev.data);
      if (msg.id && pending.has(msg.id)) {
        const { res, rej } = pending.get(msg.id);
        pending.delete(msg.id);
        if (msg.error) rej(new Error(msg.error.message));
        else res(msg.result);
      }
    };
    const send = (method, params = {}) => new Promise((res, rej) => {
      const id = ++seq;
      pending.set(id, { res, rej });
      ws.send(JSON.stringify({ id, method, params }));
    });

    await send('Page.enable');
    // Crucial: force transparent alpha=0 default viewport background (zero white matte!)
    await send('Emulation.setDefaultBackgroundColorOverride', {
      color: { r: 0, g: 0, b: 0, a: 0 },
    });

    for (const spec of ALL_SPECS) {
      const svgMarkup = spec.source === 'tray' ? traySvg : iconSvg;
      await send('Emulation.setDeviceMetricsOverride', {
        width: spec.size,
        height: spec.size,
        deviceScaleFactor: 1,
        mobile: false,
      });

      const html = `<!doctype html><html><head><meta charset="utf-8"><style>
        html,body{margin:0;padding:0;width:${spec.size}px;height:${spec.size}px;background:transparent;overflow:hidden}
        svg{display:block;width:${spec.size}px;height:${spec.size}px}
      </style></head><body>${svgMarkup}</body></html>`;

      const { frameTree } = await send('Page.getFrameTree');
      await send('Page.setDocumentContent', { frameId: frameTree.frame.id, html });
      // Allow 2 animation frames for crisp vector layout & gradient paint
      await send('Runtime.evaluate', {
        expression: 'new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))',
        awaitPromise: true,
      });

      const shot = await send('Page.captureScreenshot', {
        format: 'png',
        fromSurface: true,
        clip: { x: 0, y: 0, width: spec.size, height: spec.size, scale: 1 },
      });

      const pngBuf = Buffer.from(shot.data, 'base64');
      const decoded = decodePngRgba(pngBuf);
      if (decoded.width !== spec.size || decoded.height !== spec.size || decoded.colorType !== 6) {
        throw new Error(`Rasterized ${spec.size}px PNG has unexpected format (${decoded.width}x${decoded.height}, ct=${decoded.colorType})`);
      }

      const stats = analyzeRgba(decoded.width, decoded.height, decoded.rgba);
      const payload = spec.encoding === 'dib32'
        ? encodeDib32Frame(decoded.width, decoded.height, decoded.rgba)
        : pngBuf;

      results.push({
        ...spec,
        pngBuf,
        payload,
        stats,
      });
    }

    return { chromium, results };
  } finally {
    if (ws) ws.close();
    child.kill();
    await new Promise((r) => setTimeout(r, 250));
    fs.rmSync(tmpProfile, { recursive: true, force: true });
  }
}

async function main() {
  const verifyOnly = process.argv.includes('--verify-only');

  if (!verifyOnly) {
    if (!fs.existsSync(ICON_SVG_PATH) || !fs.existsSync(TRAY_SVG_PATH)) {
      throw new Error('Missing source SVGs in assets/brand/');
    }
    fs.mkdirSync(PNG_DIR, { recursive: true });

    const iconSvgBuf = fs.readFileSync(ICON_SVG_PATH);
    const traySvgBuf = fs.readFileSync(TRAY_SVG_PATH);

    const { chromium, results } = await rasterizeAllFrames(
      iconSvgBuf.toString('utf8'),
      traySvgBuf.toString('utf8')
    );

    // Write lossless RGBA PNGs
    for (const r of results) {
      fs.writeFileSync(path.join(PNG_DIR, `redbrim-${r.size}.png`), r.pngBuf);
    }

    // Write full 10-frame Redbrim.ico & 4-frame RedbrimTray.ico
    const mainIco = packIco(results);
    const trayIco = packIco(results.filter((r) => TRAY_SIZES.includes(r.size)));
    fs.writeFileSync(MAIN_ICO_PATH, mainIco.buffer);
    fs.writeFileSync(TRAY_ICO_PATH, trayIco.buffer);

    const manifest = {
      generator: 'eng/build-ico.mjs',
      renderer: path.basename(chromium),
      sources: {
        iconSvg: { path: 'assets/brand/redbrim-icon.svg', sha256: sha256(iconSvgBuf) },
        traySvg: { path: 'assets/brand/redbrim-tray.svg', sha256: sha256(traySvgBuf) },
      },
      outputs: {
        mainIco: {
          path: 'assets/brand/Redbrim.ico',
          sha256: sha256(mainIco.buffer),
          bytes: mainIco.buffer.length,
          frames: mainIco.frames,
        },
        trayIco: {
          path: 'assets/brand/RedbrimTray.ico',
          sha256: sha256(trayIco.buffer),
          bytes: trayIco.buffer.length,
          frames: trayIco.frames,
        },
      },
      pngs: results.map((r) => ({
        size: r.size,
        path: `assets/brand/png/redbrim-${r.size}.png`,
        source: r.source,
        bytes: r.pngBuf.length,
        sha256: sha256(r.pngBuf),
        transparentRatio: r.stats.transparentRatio,
        bounds: r.stats.bounds,
      })),
    };
    fs.writeFileSync(MANIFEST_PATH, JSON.stringify(manifest, null, 2) + '\n', 'utf8');
  }

  // Always independently parse & verify both ICO binaries from disk
  const mainCheck = verifyIcoFile(MAIN_ICO_PATH, [...TRAY_SIZES, ...HERO_SIZES]);
  const trayCheck = verifyIcoFile(TRAY_ICO_PATH, TRAY_SIZES);

  console.log(JSON.stringify({ status: 'ok', mainIco: mainCheck, trayIco: trayCheck }, null, 2));
}

main().catch((err) => {
  console.error('[build-ico] FAILED:', err);
  process.exit(1);
});
