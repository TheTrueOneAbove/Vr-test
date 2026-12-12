/** PeerJS mesh: first peer to claim the room id is the host (game authority). Everyone connects to everyone; voice = WebRTC calls. */
export class Net {
  constructor(cfg) { this.cfg = cfg; this.conns = new Map(); this.calls = new Map(); this.h = {}; this.id = null; this.hostId = null; this.isHost = false; this.mic = null; }
  on(t, f) { this.h[t] = f; }
  emit(t, ...a) { this.h[t] && this.h[t](...a); }
  opts() {
    const c = this.cfg, o = { debug: 0, config: { iceServers: [{ urls: 'stun:stun.l.google.com:19302' }, { urls: 'stun:stun1.l.google.com:19302' }] } };
    if (c.turn) o.config.iceServers.push({ urls: c.turn, username: c.turnUser || undefined, credential: c.turnPass || undefined });
    if (c.host) { o.host = c.host; if (c.port) o.port = +c.port; o.path = c.path || '/'; o.secure = c.secure !== 'false'; }
    return o;
  }
  async getMic() {
    try {
      this.mic = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true }, video: false });
    } catch (e) { this.mic = null; }
    return !!this.mic;
  }
  start(code) {
    this.hostId = 'bearape-' + code.toLowerCase().replace(/[^a-z0-9]/g, '') + '-host';
    return new Promise((resolve, reject) => {
      const tryHost = () => {
        const p = new Peer(this.hostId, this.opts());
        const to = setTimeout(() => reject(new Error('server timeout')), 12000);
        p.on('open', id => { clearTimeout(to); this.peer = p; this.id = id; this.isHost = true; this.wire(); resolve('host'); });
        p.on('error', e => {
          clearTimeout(to);
          if (e.type === 'unavailable-id') { p.destroy(); tryClient(); } else reject(e);
        });
      };
      const tryClient = () => {
        const p = new Peer(undefined, this.opts());
        const to = setTimeout(() => reject(new Error('server timeout')), 12000);
        p.on('open', id => {
          this.peer = p; this.id = id; this.isHost = false; this.wire();
          const c = p.connect(this.hostId, { reliable: true, serialization: 'json' });
          const hostTo = setTimeout(() => reject(new Error('host not reachable')), 10000);
          c.on('open', () => { clearTimeout(to); clearTimeout(hostTo); this.adopt(c, true); resolve('client'); });
          c.on('error', reject);
        });
        p.on('error', e => { if (e.type !== 'peer-unavailable') reject(e); else reject(new Error('host left')); });
      };
      tryHost();
    });
  }
  wire() {
    this.peer.on('connection', c => c.on('open', () => this.adopt(c, false)));
    this.peer.on('call', call => { call.answer(this.mic || undefined); this.hookCall(call); });
    this.peer.on('disconnected', () => { try { this.peer.reconnect(); } catch (e) {} });
  }
  adopt(c, outgoing) {
    if (this.conns.has(c.peer)) { c.close(); return; }
    this.conns.set(c.peer, c);
    c.on('data', d => this.emit('msg', c.peer, d));
    c.on('close', () => { this.conns.delete(c.peer); const k = this.calls.get(c.peer); if (k) k.close(); this.calls.delete(c.peer); this.emit('leave', c.peer); });
    // host introduces everyone to the newcomer; newcomer dials them (mic call + data)
    if (this.isHost) c.send({ t: 'peers', ids: [...this.conns.keys()].filter(i => i !== c.peer) });
    if (outgoing) this.callPeer(c.peer); // the dialer starts the voice call, the other side answers with its mic
    this.emit('join', c.peer);
  }
  callPeer(id) {
    if (this.calls.has(id) || !this.mic) return;
    this.hookCall(this.peer.call(id, this.mic));
  }
  hookCall(call) {
    this.calls.set(call.peer, call);
    call.on('stream', s => this.emit('stream', call.peer, s));
    call.on('close', () => this.calls.delete(call.peer));
  }
  connectTo(id) {
    if (id === this.id || this.conns.has(id)) return;
    const c = this.peer.connect(id, { reliable: true, serialization: 'json' });
    c.on('open', () => this.adopt(c, true));
  }
  send(id, m) { const c = this.conns.get(id); if (c && c.open) c.send(m); }
  broadcast(m) { for (const c of this.conns.values()) if (c.open) c.send(m); }
  leave() { try { this.peer && this.peer.destroy(); } catch (e) {} this.conns.clear(); this.calls.clear(); }
}
