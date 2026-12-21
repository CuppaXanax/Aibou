import { readFileSync } from 'node:fs';
import { dotnet } from './_framework/dotnet.js';

const font = readFileSync(process.argv[2]);
const runtime = await dotnet.create();
runtime.Module.FS.writeFile('fixture.ttf', font);
process.exitCode = await runtime.runMain(runtime.getConfig().mainAssemblyName, ['fixture.ttf']);
