'use strict';
// Optional, read-only reference adapter. No Riot account, client lockfile or developer key.
const assert = require('node:assert/strict');
const https = require('node:https');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { performance } = require('node:perf_hooks');

function project(payload, pid) {
  const {gameMode,gameTime,mapName,mapNumber} = payload;
  if (typeof gameMode !== 'string' || !/^[A-Z0-9_]{1,32}$/.test(gameMode) ||
      gameMode.startsWith('TFT') || typeof mapName !== 'string' ||
      !/^Map[0-9]{1,3}$/.test(mapName) || !Number.isInteger(mapNumber) ||
      mapName !== 'Map'+mapNumber || !Number.isFinite(gameTime) ||
      gameTime < 0 || gameTime > 86400 || !Number.isSafeInteger(pid) || pid <= 0) {
    throw Error('Unsupported summary');
  }
  return {version:1,pid,process:'League of Legends',timestampMs:Date.now(),
    scene:'对局',mode:gameMode,location:mapName,loopSeconds:Math.floor(gameTime)};
}
function readStats(agent) {
  return new Promise((resolve,reject)=>{
    const req=https.get('https://127.0.0.1:2999/liveclientdata/gamestats',
      {agent,timeout:480},res=>{
        if (!res.socket.authorized || res.statusCode!==200) {
          res.resume(); reject(Error('No game')); return;
        }
        let n=0; const chunks=[];
        res.on('data',b=>{n+=b.length;if(n>8192)res.destroy(Error('Size'));else chunks.push(b)});
        res.on('error',reject);
        res.on('end',()=>{
          try{resolve(JSON.parse(Buffer.concat(chunks).toString('utf8')))}catch(e){reject(e)}
        });
      });
    req.on('error',reject);req.on('timeout',()=>req.destroy(Error('Timeout')));
  });
}
function matchPid() {
  if (process.platform!=='win32')throw Error('Windows 仅支持本机游戏进程。');
  const tasklist=path.join(process.env.SystemRoot,'System32','tasklist.exe');
  const csv=execFileSync(tasklist,['/fi','imagename eq League of Legends.exe','/fo','csv','/nh'],
    {encoding:'utf8',windowsHide:true,timeout:4000});
  const ids=[...csv.matchAll(/^"League of Legends\.exe","(\d+)"/gmi)];
  if(ids.length!==1)throw Error('请先进入单个英雄联盟对局。');
  return Number(ids[0][1]);
}
function run(cert,port) {
  if(!Number.isInteger(port)||port<1024||port>65535)throw Error('端口无效');
  const pid=matchPid();
  const agent=new https.Agent({ca:fs.readFileSync(cert),keepAlive:true,maxSockets:1,rejectUnauthorized:true});
  let busy=false,checked=performance.now(),closed=false;
  const server=http.createServer(async(req,res)=>{
    if(req.method!=='GET'||req.url!=='/v1/state'||req.headers['x-xunji-client']!=='1'||
       req.headers.host!=='127.0.0.1:'+port||req.headers.origin||busy||closed) {
      res.writeHead(403);res.end();return;
    }
    busy=true;
    try{
      if(performance.now()-checked>2000) {
        if(matchPid()!==pid)throw Error('New process');
        checked=performance.now();
      }
      process.kill(pid,0); // Existence check. Signal zero never stops the game.
      const state=project(await readStats(agent),pid);
      process.kill(pid,0);
      res.writeHead(200,{'Content-Type':'application/json','Cache-Control':'no-store'});
      res.end(JSON.stringify(state));
    }catch{res.writeHead(503);res.end()}
    finally{busy=false}
  });
  const stop=()=>{closed=true;clearInterval(monitor);server.close();agent.destroy()};
  const monitor=setInterval(()=>{try{process.kill(pid,0)}catch{stop()}},1000);
  server.on('error',()=>{console.error('无法监听该本机端口。');stop();process.exitCode=1});
  server.listen(port,'127.0.0.1',()=>console.log('已绑定当前对局，仅本机可用。端口 '+port+'，按 Ctrl+C 停止。'));
  process.once('SIGINT',stop);process.once('SIGTERM',stop);
}
if (process.argv[2]==='--self-test') {
  const f={gameMode:'TEST',mapName:'Map1',mapNumber:1,gameTime:32.75,playerName:'private'};
  const state=project(f,1234);
  assert.equal(state.loopSeconds,32);assert.equal(state.location,'Map1');
  assert(!JSON.stringify(state).includes('private'));
  for(const patch of [{gameMode:'TFT'},{gameTime:-1},{mapNumber:2},{mapName:'bad'}])
    assert.throws(()=>project({...f,...patch},1234));
  console.log('PASS · synthetic summary only');
} else if (process.argv[2]) {
  try{run(process.argv[2],Number(process.argv[3]??38746))}
  catch(e){console.error('无法启动，请核对 Windows 对局进程、Riot 官方证书和端口。');process.exitCode=1}
} else {
  console.log('node bridge.cjs <path-to-official-riotgames.pem> [port]');
}
