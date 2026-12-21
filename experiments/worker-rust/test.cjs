const { spawn } = require('node:child_process');
const assert = require('node:assert/strict');
const binary = process.argv[2];
if (!binary) throw Error('Pass the compiled executable');
const child = spawn(binary, ['60'], { stdio: ['pipe', 'pipe', 'inherit'] });
let data = '';
child.stdout.setEncoding('utf8');
child.stdout.on('data', chunk => { data += chunk; });
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
(async () => {
  child.stdin.write('wake\nwake\nwake\ndone\ndone\nwake\ndone\ninvalid\nquit\n');
  child.stdin.end();
  const status = await new Promise(resolve => child.on('close', resolve));
  assert.equal(status, 0);
  assert.equal(data.replaceAll('\r', ''), 'scan\nscan\nscan\nerror\n');
  console.log('Protocol test passed');
})().catch(error => { console.error(error); child.kill(); process.exitCode = 1; });
