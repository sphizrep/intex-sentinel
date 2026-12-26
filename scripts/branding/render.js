const { chromium } = require('playwright');
const fs = require('fs');
(async () => {
  const jobs = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
  const b = await chromium.launch(); const p = await b.newPage();
  for (const j of jobs) {
    await p.setViewportSize({ width: j.size, height: j.size });
    const svg = j.svg.replace('<svg ', `<svg width="${j.size}" height="${j.size}" `);
    await p.setContent(`<html><body style="margin:0;background:transparent">${svg}</body></html>`);
    await p.locator('svg').first().screenshot({ path: j.out, omitBackground: true });
  }
  await b.close();
})().catch(e => {
  console.error(e);
  process.exitCode = 1;
});
