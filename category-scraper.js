/*
- This script is designed to be run in the browser console on a MediaWiki category page.
- Crawls the category and its subcategories, deduplicates pages by unique slug,
  fetches raw wikitext once per slug, parses version + infobox metadata, and zips everything.
- Example page: https://barotraumagame.com/wiki/Category:Game_Mechanics
*/

(async () => {
  const CONFIG = {
    MAX_DEPTH: 4,     // How many subcategory levels deep to crawl
    CONCURRENCY: 4,   // Parallel ?action=raw GET requests (keep 3-5 to avoid Cloudflare rate limits)
    DELAY_MS: 120     // Polite delay between requests per worker
  };

  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const origin = window.location.origin;

  // --- URL & Slug Helpers ---
  function getSlug(urlStr) {
    const u = new URL(urlStr, origin);
    let title = u.searchParams.get('title');
    if (!title) {
      const parts = u.pathname.split('/wiki/');
      title = parts.length > 1 ? parts[1] : u.pathname.split('/').pop();
    }
    return decodeURIComponent(title || 'Unknown')
      .trim()
      .replace(/\s+/g, '_')
      .replace(/[\\/:*?"<>|]+/g, '_');
  }

  function getCategorySegment(urlStr) {
    return getSlug(urlStr).replace(/^Category:/i, '');
  }

  function getCanonicalUrl(urlStr) {
    const u = new URL(urlStr, origin);
    u.hash = '';
    const title = u.searchParams.get('title');
    u.search = title ? `?title=${encodeURIComponent(title)}` : '';
    return u.href;
  }

  function getRawSourceUrl(canonicalUrl) {
    const u = new URL(canonicalUrl, origin);
    u.searchParams.set('action', 'raw');
    return u.href;
  }

  // --- Wikitext Parsers (Version & Infobox Metadata) ---
  function parseVersion(wikitext) {
    const match = wikitext.match(/\{\{\s*version\s*\|\s*([^|}\n]+)\s*(?:\|[^}]*)?\}\}/i);
    return match ? match[1].trim() : null;
  }

  function parseInfobox(wikitext) {
    const startMatch = wikitext.match(/\{\{\s*([^|\n{}]*?infobox[^|\n{}]*)/i);
    if (!startMatch) return {};

    const startIdx = startMatch.index;
    const infoboxType = startMatch[1].trim();

    // Walk from opening '{{' tracking {{ }} and [[ ]] nesting depth
    let braceDepth = 0;
    let bracketDepth = 0;
    let endIdx = -1;
    let i = startIdx;

    while (i < wikitext.length) {
      const two = wikitext.slice(i, i + 2);
      if (two === '{{') {
        braceDepth++;
        i += 2;
        continue;
      }
      if (two === '}}') {
        braceDepth--;
        i += 2;
        if (braceDepth === 0) {
          endIdx = i;
          break;
        }
        continue;
      }
      if (two === '[[') {
        bracketDepth++;
        i += 2;
        continue;
      }
      if (two === ']]') {
        bracketDepth = Math.max(0, bracketDepth - 1);
        i += 2;
        continue;
      }
      i++;
    }

    if (endIdx === -1) return {};

    // Extract inner body after template name, before closing '}}'
    const fullBlock = wikitext.slice(startIdx + 2, endIdx - 2);
    const firstPipe = fullBlock.indexOf('|');
    if (firstPipe === -1) return { _infoboxType: infoboxType };

    const body = fullBlock.slice(firstPipe + 1);

    // Split parameters only at top-level '|' (braceDepth === 0 && bracketDepth === 0)
    const params = [];
    let current = '';
    braceDepth = 0;
    bracketDepth = 0;

    for (let j = 0; j < body.length; j++) {
      const two = body.slice(j, j + 2);
      if (two === '{{') {
        braceDepth++;
        current += two;
        j++;
        continue;
      }
      if (two === '}}') {
        braceDepth = Math.max(0, braceDepth - 1);
        current += two;
        j++;
        continue;
      }
      if (two === '[[') {
        bracketDepth++;
        current += two;
        j++;
        continue;
      }
      if (two === ']]') {
        bracketDepth = Math.max(0, bracketDepth - 1);
        current += two;
        j++;
        continue;
      }
      if (body[j] === '|' && braceDepth === 0 && bracketDepth === 0) {
        params.push(current);
        current = '';
        continue;
      }
      current += body[j];
    }
    if (current.trim()) params.push(current);

    const metadata = { _infoboxType: infoboxType };

    for (const rawParam of params) {
      const cleaned = rawParam.replace(/<!--[\s\S]*?-->/g, '').trim();
      const eqIdx = cleaned.indexOf('=');
      if (eqIdx === -1) continue;

      const key = cleaned.slice(0, eqIdx).trim();
      const value = cleaned.slice(eqIdx + 1).trim();
      if (key && value !== '') {
        metadata[key] = value;
      }
    }

    return metadata;
  }

  // --- 1. Zero-Dependency In-Memory ZIP Builder ---
  const crcTable = new Uint32Array(256);
  for (let i = 0; i < 256; i++) {
    let c = i;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    crcTable[i] = c >>> 0;
  }
  const crc32 = (bytes) => {
    let crc = 0xffffffff;
    for (let i = 0; i < bytes.length; i++) {
      crc = (crc >>> 8) ^ crcTable[(crc ^ bytes[i]) & 0xff];
    }
    return (crc ^ 0xffffffff) >>> 0;
  };

  function createZipBlob(fileEntries) {
    const encoder = new TextEncoder();
    const localParts = [];
    const centralParts = [];
    let offset = 0;

    for (const file of fileEntries) {
      const nameBytes = encoder.encode(file.name);
      const dataBytes = encoder.encode(file.content);
      const crc = crc32(dataBytes);

      const localHeader = new Uint8Array(30 + nameBytes.length);
      const lv = new DataView(localHeader.buffer);
      lv.setUint32(0, 0x04034b50, true);
      lv.setUint16(4, 20, true);
      lv.setUint16(6, 0x0800, true);
      lv.setUint16(8, 0, true);
      lv.setUint32(14, crc, true);
      lv.setUint32(18, dataBytes.length, true);
      lv.setUint32(22, dataBytes.length, true);
      lv.setUint16(26, nameBytes.length, true);
      localHeader.set(nameBytes, 30);

      localParts.push(localHeader, dataBytes);

      const centralHeader = new Uint8Array(46 + nameBytes.length);
      const cv = new DataView(centralHeader.buffer);
      cv.setUint32(0, 0x02014b50, true);
      cv.setUint16(4, 20, true);
      cv.setUint16(6, 20, true);
      cv.setUint16(8, 0x0800, true);
      cv.setUint16(10, 0, true);
      cv.setUint32(16, crc, true);
      cv.setUint32(20, dataBytes.length, true);
      cv.setUint32(24, dataBytes.length, true);
      cv.setUint16(28, nameBytes.length, true);
      cv.setUint32(42, offset, true);
      centralHeader.set(nameBytes, 46);

      centralParts.push(centralHeader);
      offset += localHeader.length + dataBytes.length;
    }

    const centralSize = centralParts.reduce((acc, part) => acc + part.length, 0);
    const eocd = new Uint8Array(22);
    const ev = new DataView(eocd.buffer);
    ev.setUint32(0, 0x06054b50, true);
    ev.setUint16(8, fileEntries.length, true);
    ev.setUint16(10, fileEntries.length, true);
    ev.setUint32(12, centralSize, true);
    ev.setUint32(16, offset, true);

    return new Blob([...localParts, ...centralParts, eocd], { type: 'application/zip' });
  }

  // --- 2. Pure HTML Category Crawler (No api.php) ---
  async function getCategoryLinksFromHtml(categoryUrl) {
    const subcats = new Set();
    const pages = new Set();
    let nextUrl = categoryUrl;

    while (nextUrl) {
      const res = await fetch(nextUrl, { credentials: 'same-origin' });
      if (!res.ok) throw new Error(`HTTP ${res.status} on ${nextUrl}`);
      const html = await res.text();
      const doc = new DOMParser().parseFromString(html, 'text/html');

      // Subcategories (#mw-subcategories)
      doc.querySelectorAll('#mw-subcategories a[href]').forEach((a) => {
        const href = new URL(a.getAttribute('href'), origin);
        href.hash = '';
        if (
          href.href.includes('Category:') &&
          !href.searchParams.has('subcatfrom') &&
          !href.searchParams.has('subcatuntil')
        ) {
          subcats.add(getCanonicalUrl(href.href));
        }
      });

      // Pages (#mw-pages)
      doc.querySelectorAll('#mw-pages .mw-content-ltr a[href]').forEach((a) => {
        const href = new URL(a.getAttribute('href'), origin);
        href.hash = '';
        const isPagination =
          href.searchParams.has('pagefrom') || href.searchParams.has('pageuntil');
        const isMetaNamespace =
          /\/(Category|Special|Help|File|Template|Talk|User):/i.test(href.pathname);

        if (!isPagination && !isMetaNamespace && !href.searchParams.has('action')) {
          pages.add(getCanonicalUrl(href.href));
        }
      });

      // Follow "(next page)" if >200 items
      const nextLink = [...doc.querySelectorAll('#mw-pages a[href*="pagefrom="]')].find(
        (a) => a.textContent.toLowerCase().includes('next page')
      );
      nextUrl = nextLink ? new URL(nextLink.getAttribute('href'), origin).href : null;
      if (nextUrl) await sleep(CONFIG.DELAY_MS);
    }

    return { subcats: [...subcats], pages: [...pages] };
  }

  const visitedCategories = new Set();
  const itemsBySlug = new Map(); // Unique articles keyed strictly by slug

  const manifest = {
    rootUrl: getCanonicalUrl(window.location.href),
    generatedAt: new Date().toISOString(),
    categories: {},
    uniqueSlugsCount: 0
  };

  async function crawlCategories(categoryUrl, pathSegments, depth) {
    const cleanUrl = getCanonicalUrl(categoryUrl);
    if (visitedCategories.has(cleanUrl) || depth > CONFIG.MAX_DEPTH) return;
    visitedCategories.add(cleanUrl);

    const pathStr = pathSegments.join('__');
    console.log(`📂 [Scanning Category] ${pathStr}`);

    try {
      const { subcats, pages } = await getCategoryLinksFromHtml(cleanUrl);
      manifest.categories[pathStr] = {
        url: cleanUrl,
        subcategories: subcats,
        pages
      };

      for (const pageUrl of pages) {
        const slug = getSlug(pageUrl);
        if (itemsBySlug.has(slug)) {
          // Already tracked: record additional category membership without duplicating item
          const existing = itemsBySlug.get(slug);
          if (!existing.categories.includes(pathStr)) {
            existing.categories.push(pathStr);
          }
        } else {
          itemsBySlug.set(slug, {
            slug,
            version: null,
            url: pageUrl,
            categories: [pathStr],
            content: null,
            metadata: {}
          });
        }
      }

      await sleep(CONFIG.DELAY_MS);

      for (const subcatUrl of subcats) {
        const subName = getCategorySegment(subcatUrl);
        await crawlCategories(subcatUrl, [...pathSegments, subName], depth + 1);
      }
    } catch (err) {
      console.error(`❌ Failed category ${cleanUrl}:`, err);
    }
  }

  // --- 3. Fetch Each Unique Slug Once via ?action=raw ---
  async function fetchAllUniqueSlugs() {
    const items = [...itemsBySlug.values()];
    const total = items.length;
    let index = 0;
    let completed = 0;

    async function worker() {
      while (index < total) {
        if (window.__stopWikiScraper) return;
        const item = items[index++];
        const rawUrl = getRawSourceUrl(item.url);

        try {
          const res = await fetch(rawUrl, { credentials: 'same-origin' });
          if (!res.ok) throw new Error(`HTTP ${res.status}`);
          const text = await res.text();

          item.content = text;
          item.version = parseVersion(text);
          item.metadata = parseInfobox(text);

          completed++;
          console.log(`[${completed}/${total}] ✅ Fetched slug: ${item.slug} (v${item.version ?? 'unknown'})`);
        } catch (err) {
          completed++;
          console.error(`[${completed}/${total}] ❌ Failed slug: ${item.slug}`, err.message);
        }

        await sleep(CONFIG.DELAY_MS);
      }
    }

    const workers = Array.from({ length: CONFIG.CONCURRENCY }, () => worker());
    await Promise.all(workers);
  }

  // --- Run Pipeline ---
  window.__stopWikiScraper = false;
  const rootSegment = getCategorySegment(window.location.href);

  console.log(`🚀 Step 1/3: Mapping category tree from "${rootSegment}"...`);
  await crawlCategories(window.location.href, [rootSegment], 0);

  manifest.uniqueSlugsCount = itemsBySlug.size;
  console.log(`🚀 Step 2/3: Found ${itemsBySlug.size} unique slugs. Fetching raw content...`);

  await fetchAllUniqueSlugs();

  // Helper to build and trigger the ZIP download (also callable manually via window.downloadWikiZip())
  window.downloadWikiZip = () => {
    const zipEntries = [
      { name: '_manifest.json', content: JSON.stringify(manifest, null, 2) }
    ];

    for (const item of itemsBySlug.values()) {
      if (item.content === null) continue;

      // Structured JSON item: { slug, version, url, categories, content, metadata }
      zipEntries.push({
        name: `items/${item.slug}.json`,
        content: JSON.stringify(item, null, 2)
      });

      // Raw wikitext file (unique by slug)
      zipEntries.push({
        name: `raw/${item.slug}.md`,
        content: item.content
      });
    }

    const zipBlob = createZipBlob(zipEntries);
    const a = document.createElement('a');
    a.href = URL.createObjectURL(zipBlob);
    a.download = `${rootSegment}__wiki_dump.zip`;
    document.body.appendChild(a);
    a.click();
    a.remove();
    console.log(`🎉 Downloaded ${zipEntries.length} files (${itemsBySlug.size} unique slugs) in ${rootSegment}__wiki_dump.zip!`);
  };

  console.log(`🚀 Step 3/3: Packing ${itemsBySlug.size} unique items into ZIP...`);
  window.downloadWikiZip();
})();