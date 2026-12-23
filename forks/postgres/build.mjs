import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync, mkdirSync, copyFileSync, mkdtempSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';

const root = fileURLToPath(new URL('../../', import.meta.url));
const out = join(root, 'obj', 'holos-pg');
mkdirSync(out, {recursive:true});
const work = mkdtempSync(join(out, 'build-'));
const run = (cmd, args, cwd=work) => execFileSync(cmd,args,{cwd,stdio:'inherit'});
function checkout(name, repo, revision) {
  const dir = join(work,name);
  run('git',['clone','-q','-c','advice.detachedHead=false','--depth','1','--branch','v10.0.3','https://github.com/npgsql/'+repo+'.git',dir]);
  if (execFileSync('git',['rev-parse','HEAD'],{cwd:dir,encoding:'utf8'}).trim() !== revision) throw Error('Unexpected source revision');
  copyFileSync(join(dir,'LICENSE'),join(work,name+'.LICENSE'));
  return dir;
}
function patch(file,before,after) {
  const src=readFileSync(file,'utf8').replaceAll('\r\n','\n');
  if (src.split(before).length !== 2) throw Error('Review patch '+file);
  writeFileSync(file,src.replace(before,()=>after));
}
const driver=checkout('driver','npgsql','d3768398c17877b3a916c3c4d87e8e11698991fc');
const provider=checkout('provider','efcore.pg','5e912bf071068a44e5abbdab497b313ba99d3ee1');
const driverProject=join(driver,'src/Npgsql/Npgsql.csproj');
const providerProject=join(provider,'src/EFCore.PG/EFCore.PG.csproj');
patch(join(driver,'Directory.Packages.props'),'Scriban.Signed" Version="6.5.1','Scriban.Signed" Version="7.7.0');
for (const dir of [driver,provider])
  patch(join(dir,'src/Directory.Build.props'),'<PackageReference Include="Microsoft.SourceLink.GitHub" PrivateAssets="All" />','');
patch(driverProject,'net8.0;net9.0;net10.0','net10.0');
patch(providerProject,'<PackageReference Include="Npgsql" />','<ProjectReference Include="../../../driver/src/Npgsql/Npgsql.csproj" />');
patch(join(driver,'src/Npgsql/NpgsqlCommand.cs'),
  'if (EnableSqlRewriting)\n                    goto case PlaceholderType.Named;',
  `if (EnableSqlRewriting && commandText.AsSpan().IndexOfAny(';', '@', ':') >= 0)
                    goto case PlaceholderType.Named;`);
const helper=join(provider,'src/EFCore.PG/Storage/Internal/NpgsqlSqlGenerationHelper.cs');
patch(helper,'private static readonly HashSet<string> ReservedWords;',`private static readonly HashSet<string> ReservedWords;
    private static readonly HashSet<string> AsciiReservedWords;`);
patch(helper,'(string)r["ReservedWord"])];',`(string)r["ReservedWord"])];
            AsciiReservedWords = new(ReservedWords, StringComparer.OrdinalIgnoreCase);`);
patch(helper,'if (ReservedWords.Contains(identifier.ToUpperInvariant()))',`if (System.Text.Ascii.IsValid(identifier)
            ? AsciiReservedWords.Contains(identifier)
            : ReservedWords.Contains(identifier.ToUpperInvariant()))`);
for (const dir of [driver,provider]) {
  patch(join(dir,'Directory.Build.props'),'</Project>',`  <ItemGroup>
    <AssemblyMetadata Include="HolosFork" Value="10.0.3-holos.1" />
  </ItemGroup>
</Project>`);
}
run('dotnet',['build',providerProject,'-c','Release','-p:TreatWarningsAsErrors=false','-v:q'],provider);
const feed = join(work,'feed');
run('dotnet',['pack',join(root,'forks/postgres/Stack.csproj'),'-c','Release','-p:ForkDir='+work,'-o',feed],root);
console.log('Private feed:',feed);
