// Works round a Node-on-Windows quirk on this machine: lstat/stat report dev = 0 while fstat reports the real volume id.
const fs = require('fs'); const { syncBuiltinESMExports } = require('module');
function fix(orig) {
  return function (p, opts) {
    const s = orig.call(fs, p, opts);
    try {
      if (s && (s.dev === 0n || s.dev === 0) && !s.isSymbolicLink()) {
        const d = fs.openSync(p, s.isDirectory() ? fs.constants.O_RDONLY : 'r');
        try { const h = fs.fstatSync(d, { bigint: typeof s.dev === 'bigint' }); if (h.ino === s.ino) s.dev = h.dev; } finally { fs.closeSync(d); }
      }
    } catch (e) {}
    return s;
  };
}
fs.lstatSync = fix(fs.lstatSync); fs.statSync = fix(fs.statSync);
syncBuiltinESMExports();
function fixAsync(orig) {
  return async function (p, opts) {
    const s = await orig.call(fs.promises, p, opts);
    try {
      if (s && (s.dev === 0n || s.dev === 0) && !s.isSymbolicLink()) {
        const d = fs.openSync(p, 'r');
        try { const h = fs.fstatSync(d, { bigint: typeof s.dev === 'bigint' }); if (h.ino === s.ino) s.dev = h.dev; } finally { fs.closeSync(d); }
      }
    } catch (e) {}
    return s;
  };
}
fs.promises.lstat = fixAsync(fs.promises.lstat); fs.promises.stat = fixAsync(fs.promises.stat);
syncBuiltinESMExports();
