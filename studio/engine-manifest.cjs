// electron-builder afterSign: hash the final native executable bytes before NSIS packages them.
const fs=require('node:fs/promises');const path=require('node:path');const crypto=require('node:crypto');
module.exports=async function(context){const dir=path.join(context.appOutDir,'resources','engine');const m={};for(const name of ['Foxhound.exe','victory.exe']){const data=await fs.readFile(path.join(dir,name));m[name]=crypto.createHash('sha256').update(data).digest('hex');}await fs.writeFile(path.join(dir,'engine-integrity.json'),JSON.stringify(m,null,2));};
