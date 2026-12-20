#!/usr/bin/env python3
"""Convert a vmess/vless/trojan/ss share link (env V2RAY_LINK) into an Xray config.
Local inbounds: SOCKS5 127.0.0.1:10808, HTTP 127.0.0.1:10809.
Usage: V2RAY_LINK='...' python3 v2ray_to_xray.py out.json"""
import os, sys, json, base64
from urllib.parse import urlsplit, parse_qs, unquote


def b64d(s):
    s = s.strip().replace('-', '+').replace('_', '/')
    s += '=' * (-len(s) % 4)
    return base64.b64decode(s).decode('utf-8', 'ignore')


def q(qs):
    return {k: v[0] for k, v in parse_qs(qs, keep_blank_values=True).items()}


def stream(net, sec, p, addr):
    net = (net or 'tcp').lower()
    net = {'h2': 'http', 'splithttp': 'xhttp'}.get(net, net)
    ss = {'network': net}
    host = p.get('host', '')
    path = p.get('path', '') or '/'
    if net == 'ws':
        ss['wsSettings'] = {'path': path, 'headers': ({'Host': host} if host else {})}
    elif net == 'grpc':
        ss['grpcSettings'] = {'serviceName': p.get('serviceName') or p.get('path', ''),
                              'multiMode': p.get('mode') == 'multi'}
    elif net == 'httpupgrade':
        ss['httpupgradeSettings'] = {'path': path, 'host': host}
    elif net == 'xhttp':
        ss['xhttpSettings'] = {'path': path, 'host': host, 'mode': p.get('mode', 'auto')}
    elif net == 'http':
        ss['httpSettings'] = {'path': path, 'host': [h for h in host.split(',') if h]}
    elif net == 'tcp' and p.get('headerType') == 'http':
        ss['tcpSettings'] = {'header': {'type': 'http', 'request': {
            'path': [path], 'headers': {'Host': [h for h in host.split(',') if h]}}}}
    sec = (sec or 'none').lower()
    if sec == 'tls':
        tls = {'serverName': p.get('sni') or p.get('peer') or host or addr,
               'allowInsecure': p.get('allowInsecure', p.get('insecure', '0')) in ('1', 'true')}
        if p.get('fp'): tls['fingerprint'] = p['fp']
        if p.get('alpn'): tls['alpn'] = p['alpn'].split(',')
        ss['security'] = 'tls'; ss['tlsSettings'] = tls
    elif sec == 'reality':
        ss['security'] = 'reality'
        ss['realitySettings'] = {'serverName': p.get('sni', ''), 'fingerprint': p.get('fp') or 'chrome',
                                 'publicKey': p.get('pbk', ''), 'shortId': p.get('sid', ''),
                                 'spiderX': p.get('spx', '')}
    return ss


def parse(link):
    link = link.strip()
    sch = link.split('://', 1)[0].lower()
    if sch == 'vmess':
        j = json.loads(b64d(link[8:]))
        addr, port = j['add'], int(j['port'])
        p = {'host': j.get('host', ''), 'path': j.get('path', ''), 'sni': j.get('sni', ''),
             'alpn': j.get('alpn', ''), 'fp': j.get('fp', ''), 'headerType': j.get('type', '')}
        sec = 'tls' if j.get('tls') in ('tls', True, '1') else 'none'
        out = {'protocol': 'vmess', 'settings': {'vnext': [{'address': addr, 'port': port, 'users': [
            {'id': j['id'], 'alterId': int(j.get('aid', 0) or 0), 'security': j.get('scy') or 'auto'}]}]},
            'streamSettings': stream(j.get('net', 'tcp'), sec, p, addr)}
    else:
        u = urlsplit(link)
        p = q(u.query)
        if sch in ('vless', 'trojan'):
            addr, port = u.hostname, u.port
            if sch == 'vless':
                user = {'id': unquote(u.username), 'encryption': p.get('encryption', 'none')}
                if p.get('flow'): user['flow'] = p['flow']
                out = {'protocol': 'vless', 'settings': {'vnext': [{'address': addr, 'port': port, 'users': [user]}]},
                       'streamSettings': stream(p.get('type', 'tcp'), p.get('security', 'none'), p, addr)}
            else:
                out = {'protocol': 'trojan', 'settings': {'servers': [{'address': addr, 'port': port,
                       'password': unquote(u.username)}]},
                       'streamSettings': stream(p.get('type', 'tcp'), p.get('security', 'tls'), p, addr)}
        elif sch == 'ss':
            rest = link[5:].split('#')[0].split('?')[0]
            if '@' in rest:
                cred, hp = rest.rsplit('@', 1)
                try: cred = b64d(cred) if ':' not in cred else unquote(cred)
                except Exception: cred = unquote(cred)
            else:
                cred, hp = b64d(rest).rsplit('@', 1)
            method, pw = cred.split(':', 1)
            addr, port = hp.rsplit(':', 1)
            out = {'protocol': 'shadowsocks', 'settings': {'servers': [{'address': addr, 'port': int(port),
                   'method': method, 'password': pw}]}}
        else:
            sys.exit('Unsupported link type: ' + sch)
    out['tag'] = 'proxy'
    return out


def main():
    link = os.environ.get('V2RAY_LINK', '').strip().splitlines()
    link = link[0].strip() if link else ''
    if not link:
        sys.exit('V2RAY_LINK is empty')
    cfg = {
        'log': {'loglevel': 'warning'},
        'inbounds': [
            {'tag': 'socks', 'listen': '127.0.0.1', 'port': 10808, 'protocol': 'socks',
             'settings': {'udp': False, 'auth': 'noauth'}},
            {'tag': 'http', 'listen': '127.0.0.1', 'port': 10809, 'protocol': 'http', 'settings': {}},
        ],
        'outbounds': [parse(link), {'tag': 'direct', 'protocol': 'freedom'}],
    }
    json.dump(cfg, open(sys.argv[1], 'w'), indent=1)


if __name__ == '__main__':
    main()
