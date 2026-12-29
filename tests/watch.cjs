// Offline viewer integration. Run with LOCAL_WATCH only. No production rooms.
const {chromium}=require(process.env.PW_LOCAL)
const {WebSocketServer}=require('ws')
const http=require('node:http'), fs=require('node:fs'), path=require('node:path')
const {spawn}=require('node:child_process')
const mode=process.argv[2]||'H264',p2p=process.argv.includes('--p2p'),light=process.argv.includes('--eco')
const root=path.resolve('dist/player-test')
const phases=[]
;(async()=>{
 const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe',
 args:[...(process.argv.includes('--software-source')?['--disable-gpu']:[]),
   '--disable-background-networking','--disable-background-timer-throttling','--disable-renderer-backgrounding',
   '--disable-backgrounding-occluded-windows','--disable-features=WebRtcHideLocalIpsWithMdns','--autoplay-policy=no-user-gesture-required']})
 const page=await browser.newPage()
 await page.setContent('<canvas width="1280" height="720"></canvas>')
 const volumeTest=process.argv.includes('--volume-test')
 const offer=await page.evaluate(async ({mode,hd,volumeTest})=>{
  const canvas=document.querySelector('canvas'),ctx=canvas.getContext('2d')
  if(hd){canvas.width=1920;canvas.height=1080;ctx.scale(1.5,1.5)}
  let n=0
  function step(){
   ctx.fillStyle='#19192d';ctx.fillRect(0,0,1280,720)
   for(let i=0;i<8;i++){
     ctx.fillStyle=['#8154e7','#5566CC','#c765b0','#ef855d','#56cb98','#7563df','#d36a76','#6490c9'][i]
     ctx.fillRect(80+i*140,120,125,250+80*Math.sin(n/20+i))
   }
   ctx.fillStyle='white';ctx.font='bold 48px sans-serif';ctx.fillText('ScreenShare   /   '+mode+'   /   '+n++,80,590)
  }
  step();setInterval(step,hd?16:33)
  const stream=canvas.captureStream(hd?60:30)
  stream.getVideoTracks()[0].contentHint='detail'
  const audio=new AudioContext(),out=audio.createMediaStreamDestination()
  const wave=audio.createOscillator(),gain=audio.createGain()
  gain.gain.value=volumeTest?0:0.02;wave.connect(gain).connect(out);wave.start()
  window.audio=audio
  const pc=window.pc=new RTCPeerConnection({iceServers:[],bundlePolicy:'max-bundle'})
  pc.addTransceiver(out.stream.getAudioTracks()[0],{direction:'sendonly',streams:[stream]})
  const v=window.tx=pc.addTransceiver(stream.getVideoTracks()[0],{direction:'sendonly',streams:[stream]})
  const formats=RTCRtpSender.getCapabilities('video').codecs.filter(c=>c.mimeType==='video/'+mode&&
    (mode!=='H264'||/profile-level-id=42e0/i.test(c.sdpFmtpLine)&&c.sdpFmtpLine.includes('packetization-mode=1')))
  if(!formats.length)throw Error('codec unavailable '+mode)
  v.setCodecPreferences(formats)
  const params=v.sender.getParameters();params.degradationPreference='maintain-resolution';await v.sender.setParameters(params)
  await pc.setLocalDescription(await pc.createOffer())
  if(pc.iceGatheringState!=='complete')await new Promise(resolve=>{pc.onicegatheringstatechange=()=>{if(pc.iceGatheringState==='complete')resolve()};setTimeout(resolve,1500)})
  return pc.localDescription.toJSON()
 },{mode,hd:process.argv.includes('--hd'),volumeTest})
 const tracks=[{trackName:'audio-test',kind:'audio'},{trackName:'video-test',kind:'video'}]
 const publication={sessionId:'synthetic',simulcast:true,source:{width:1280,height:720,frameRate:30},tracks}
 async function answer(a){
   if(!a.sdp.includes('a=recvonly')||a.sdp.includes('a=sendrecv')||a.sdp.includes('a=sendonly'))throw Error('direction')
   await page.evaluate(async a=>pc.setRemoteDescription(a),a)
   phases.push('recvonly')
 }
 // Optional full signaling test in the parent project's local workerd runtime.
 const worker=process.argv.includes('--worker')?
   await (await import('../../scripts/local-invites.mjs')).startWorker({offer,answer}):null
 if(worker&&!process.argv.includes('--short'))await worker.publish()
 const server=http.createServer(async(req,res)=>{
   try{
    let data='';for await(const chunk of req)data+=chunk
    if(worker){
      const body=JSON.parse(data),token=req.headers['x-device-token']
      const issue=req.url==='/api/invite/issue',resolve=req.url==='/api/invite/resolve'
      if(issue)await worker.publish(token)
      if(!issue&&!resolve&&!['/api/realtime/direct','/api/realtime/guest'].includes(req.url))throw Error('wrong room')
      const response=await worker.post(req.url,body,token,routeHeaders(req))
      phases.push(issue?'issued':resolve?'resolved':body.action)
      res.writeHead(response.status,{'Content-Type':'application/json'})
      res.end(await response.text())
      return
    }
    if(req.url.startsWith('/api/invite/')){
      const {roomId,code}=JSON.parse(data),id='0123456789abcdef0123456789abcdef0123'
      const issue=req.url==='/api/invite/issue'
      if(issue?roomId!==id:code!=='001234')throw Error('wrong invitation')
      phases.push(issue?'issued':'resolved')
      res.setHeader('Content-Type','application/json')
      res.end(JSON.stringify(issue?{code:'001234',ttlMs:600000}:{ticket:'a'.repeat(64)}))
      return
    }
    const {action,payload}=JSON.parse(data)
    let reply={}
    phases.push(action)
    if(action==='create-session')reply={sessionId:'receiver'}
    if(action==='tracks-new'){
      phases.push(payload.tracks[1].simulcast.preferredRid)
      reply={tracks:tracks.map((t,i)=>({...t,mid:String(i)})),requiresImmediateRenegotiation:true,sessionDescription:offer}
    }
    if(action==='renegotiate')await answer(payload.sessionDescription)
    if(action==='tracks-update'){
      phases.push(payload.tracks[0].simulcast.preferredRid)
      if(process.argv.includes('--switch'))await page.evaluate(async()=>{
        const params=tx.sender.getParameters();params.encodings[0].scaleResolutionDownBy=3
        await tx.sender.setParameters(params)
      })
    }
    res.setHeader('Content-Type','application/json');res.end(JSON.stringify(reply))
   }catch(e){console.error(e.message);res.writeHead(400);res.end('{}')}
 })
 function routeHeaders(req){
   const key=req.url.endsWith('/guest')?'x-viewer-pass':'x-room-id'
   return req.headers[key]?{[key]:req.headers[key]}:{}
 }
 const wss=new WebSocketServer({server})
 wss.on('connection',(sock,req)=>{
  let viewer
  sock.on('message',async raw=>{
   const m=JSON.parse(raw);phases.push(m.type)
   if(worker){
     const url=new URL(req.url,'http://127.0.0.1')
     if(url.search||!['/ws/guest','/ws/direct'].includes(url.pathname))throw Error('wrong room')
     if(m.type==='join'){
       viewer=await worker.join('viewer',req.headers['x-device-token'],m.peerId,url.pathname.slice(4),routeHeaders(req))
       sock.send(JSON.stringify(viewer.msg))
       viewer.socket.addEventListener('message',e=>sock.send(e.data))
     }else viewer.socket.send(JSON.stringify(m))
     return
   }
   if(m.type==='join'&&m.role==='viewer'){
     const post=o=>sock.send(JSON.stringify(o))
     post({type:'joined',role:'viewer',broadcasterId:'sender',transportMode:p2p?'p2p':'sfu',broadcastState:'live',publication:p2p?null:publication})
     if(p2p)post({type:'offer',from:'sender',payload:offer})
   }
   if(m.type==='answer')await answer(m.payload)
   if(m.type==='ice')await page.evaluate(x=>pc.addIceCandidate(x),m.payload)
  })
 })
 await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve))
 const before=Date.now()
 const child=spawn(path.join(root,'ScreenShare.exe'),['--watch-test',String(server.address().port),...(light?['--eco']:[]),...process.argv.slice(3).filter(x=>['--software','--short','--code','--cpu','--fallback','--measure','--volume-test'].includes(x))],{cwd:root,windowsHide:true,stdio:['ignore','ignore','pipe']})
 child.stderr.on('data',d=>console.log(d.toString().slice(0,150)))
 const rc=await new Promise(resolve=>child.once('exit',resolve))
 const file=path.join(root,'watch.log')
 const result=fs.existsSync(file)&&fs.statSync(file).mtimeMs>=before?fs.readFileSync(file,'utf8'):'missing'
 console.log(mode,rc,phases.join(' '),result,await page.evaluate(()=>pc.connectionState))
 console.log(await page.evaluate(async()=>{for(const r of (await pc.getStats()).values())if(r.type==='outbound-rtp'&&r.kind==='video')return {w:r.frameWidth,h:r.frameHeight,encoded:r.framesEncoded}}))
 const n=key=>Number(result.match(new RegExp(key+'=(\\d+)'))?.[1]??-1)
 const cpu=process.argv.includes('--cpu')||process.argv.includes('--software')
 const fallback=process.argv.includes('--fallback')
 const gpu=n('hw')>0&&n('gpuDraws')>0&&n('reads')===0
 const decoder=mode!=='H264'||(cpu?n('hw')===0&&n('cpu')>0:
   fallback?gpu&&n('cpu')>10:process.argv.includes('--gpu')?gpu&&n('cpu')===0:n('cpu')>0||gpu)
 const expected=process.argv.includes('--short')?['issued','resolved','join']:['join']
 const ok=(!volumeTest||n('volumeUpdates')===200)&&expected.every((action,index)=>phases[index]===action)&&(!process.argv.includes('--measure')||n('seconds')>=8)&&decoder&&(!process.argv.includes('--switch')||result.includes('size=640x360'))&&rc===0&&n('shown')>=100&&n('audio')>20&&phases.includes('leave')&&
   (p2p?phases.includes('answer'):phases.includes('tracks-update')&&phases.includes('tracks-close'))
 await worker?.dispose()
 await browser.close();wss.close();server.close();process.exit(ok?0:1)
})().catch(e=>{console.error(e.message.slice(0,200));process.exit(1)})
