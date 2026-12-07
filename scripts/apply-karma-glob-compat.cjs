'use strict'

const fs = require('node:fs')
const path = require('node:path')

let karmaRoot
try {
  karmaRoot = path.dirname(require.resolve('karma/package.json', { paths: [process.cwd()] }))
} catch (error) {
  if (error.code === 'MODULE_NOT_FOUND') process.exit(0)
  throw error
}

function replaceOnce(relativePath, before, after) {
  const filePath = path.join(karmaRoot, relativePath)
  const contents = fs.readFileSync(filePath, 'utf8')
  if (contents.includes(after)) return
  if (!contents.includes(before)) {
    throw new Error(`Unsupported Karma source in ${relativePath}; expected glob compatibility patch target`)
  }
  fs.writeFileSync(filePath, contents.replace(before, after))
}

replaceOnce(
  'lib/file-list.js',
  "const Glob = require('glob').Glob",
  "const { globSync } = require('glob')",
)
replaceOnce(
  'lib/file-list.js',
  "new Glob(pathLib.normalize(pattern), { cwd: '/', follow: true, nodir: true, sync: true })",
  "{ found: globSync(pathLib.normalize(pattern), { cwd: '/', follow: true, nodir: true }) }",
)
replaceOnce(
  'lib/file-list.js',
  'mg.statCache[path].mtime',
  'fs.statSync(path).mtime',
)
replaceOnce(
  'lib/init.js',
  "const glob = require('glob')",
  "const { globSync } = require('glob')",
)
replaceOnce('lib/init.js', 'glob.sync(pattern)', 'globSync(pattern)')
replaceOnce(
  'lib/completion.js',
  "const glob = require('glob')",
  "const { glob } = require('glob')\nconst fs = require('node:fs')",
)
replaceOnce(
  'lib/completion.js',
  "  glob(env.last + '*', { mark: true, nocase: true }, (err, files) => {\n    if (err) return console.error(err)\n\n    if (files.length === 1 && files[0].endsWith('/')) {\n      sendCompletionFiles({ last: files[0] })\n    } else {\n      console.log(files.join('\\n'))\n    }\n  })",
  "  glob(env.last + '*', { nocase: true }).then((files) => {\n    if (files.length === 1 && fs.statSync(files[0]).isDirectory()) {\n      sendCompletionFiles({ last: files[0] + '/' })\n    } else {\n      console.log(files.join('\\n'))\n    }\n  }).catch((err) => console.error(err))",
)