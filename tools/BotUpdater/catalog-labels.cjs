const fs = require('node:fs');
const path = require('node:path');

const game = process.argv[2];
const output = process.argv[3];
const language = process.argv[4] || 'schinese';
const directory = fs.readFileSync(path.join(game, 'pak01_dir.vpk'));
const signature = directory.readUInt32LE(0);
if (signature !== 0x55aa1234) throw new Error('Invalid game VPK');
let cursor = directory.readUInt32LE(4) === 2 ? 28 : 12;
const payloadStart = cursor + directory.readUInt32LE(8);
function string() {
    const end = directory.indexOf(0, cursor);
    const value = directory.toString('utf8', cursor, end);
    cursor = end + 1;
    return value;
}

const requested = new Set(['scripts/items/items_game.txt', 'resource/csgo_schinese.txt', 'resource/csgo_english.txt']);
const files = new Map();
for (let ext; (ext = string());) {
    for (let folder; (folder = string());) {
        for (let name; (name = string());) {
            const file = folder + '/' + name + '.' + ext;
            const preload = directory.readUInt16LE(cursor + 4);
            const archive = directory.readUInt16LE(cursor + 6);
            const offset = directory.readUInt32LE(cursor + 8);
            const length = directory.readUInt32LE(cursor + 12);
            cursor += 18;
            if (requested.has(file)) {
                const body = Buffer.alloc(length);
                if (archive === 0x7fff) directory.copy(body, 0, payloadStart + offset, payloadStart + offset + length);
                else {
                    const fd = fs.openSync(path.join(game, 'pak01_' + String(archive).padStart(3, '0') + '.vpk'), 'r');
                    if (fs.readSync(fd, body, 0, length, offset) !== length) throw new Error('Incomplete VPK entry');
                    fs.closeSync(fd);
                }
                files.set(file, Buffer.concat([directory.subarray(cursor, cursor + preload), body]).toString('utf8'));
            }
            cursor += preload;
        }
    }
}

// Valve KeyValues text, including duplicate object keys and quoted escapes.
function parse(text) {
    const tokens = text.match(/"[^"\\]*(?:\\.[^"\\]*)*"|\/\/[^\n]*|[{}]|\[[^\]]*\]|[^\s{}"\uFEFF]+/g);
    if (!tokens) return {};
    const clean = tokens.filter(token => !token.startsWith('//') && !token.startsWith('['));
    let index = 0;
    const decode = token => token?.startsWith('"') ? token.slice(1, -1).replace(/\\(["\\])/g, '$1') : token;
    function object(nested) {
        const result = Object.create(null);
        while (index < clean.length) {
            const key = clean[index++];
            if (key === '}') return result;
            const value = clean[index++];
            if (value === '{') {
                const child = object(true);
                if (result[decode(key)] && typeof result[decode(key)] === 'object') Object.assign(result[decode(key)], child);
                else result[decode(key)] = child;
            } else result[decode(key)] = decode(value);
        }
        if (nested) throw new Error('Unclosed KeyValues object');
        return result;
    }
    return object(false);
}
const items = parse(files.get('scripts/items/items_game.txt')).items_game;
const english = parse(files.get('resource/csgo_english.txt')).lang.Tokens;
const chinese = parse(files.get('resource/csgo_schinese.txt')).lang.Tokens;
const localized = language === 'english' ? english : chinese;
const names = new Map(Object.entries(localized).map(([k, v]) => [k.toLowerCase(), v]));
const localize = key => key && names.get(key.replace(/^#/, '').toLowerCase());
const clean = value => value == null ? value : value.replace(/\s+\|\s+/g, ' · ');
function itemName(item, depth = 0) {
    if (!item || depth > 5) return undefined;
    if (item.item_name && localize(item.item_name)) return localize(item.item_name);
    for (const prefab of (item.prefab || '').split(' ')) {
        const name = itemName(items.prefabs[prefab], depth + 1);
        if (name) return name;
    }
}
const catalog = JSON.parse(fs.readFileSync(path.join(game, 'addons/counterstrikesharp/plugins/BotRandomizer/cosmetic_catalog.json'), 'utf8'));
const paints = new Set([...catalog.weapons.flatMap(x => x.paints.map(p => p.paintKit)),
    ...catalog.knives.flatMap(x => x.paints.map(p => p.paintKit)), ...catalog.gloves.map(x => x.paintKit)]);
const paintNames = {};
for (const id of paints) {
    const item = items.paint_kits[id];
    if (item && localize(item.description_tag)) paintNames[id] = clean(localize(item.description_tag));
}
const musicNames = {};
for (const id of catalog.musicKits) {
    const item = items.music_definitions[id];
    if (item && localize(item.loc_name)) musicNames[id] = clean(localize(item.loc_name));
}
const agentsSource = fs.readFileSync('addons/counterstrikesharp/plugins/BotRandomizer/Cosmetics/RandomizerAssets.cs', 'utf8');
function agentPool(team) {
    const block = agentsSource.split('[] ' + team + 'Agents =')[1].split('];')[0];
    const result = {};
    for (const match of block.matchAll(/new\((\d+),\s*"([^"]+)"\)/g)) {
        const id = Number(match[1]);
        if (id) result[id] = clean(itemName(items.items[id])) || match[2].split('\\').pop().replace('.vmdl', '');
    }
    return result;
}
const keychainNames = {};
for (const id of catalog.keychainDefinitions) {
    const item = items.keychain_definitions[id];
    if (item) {
        const label = clean(localize(item.loc_name)) || clean(item.name);
        if (label) keychainNames[id] = label;
    }
}
const result = { Paints: paintNames, Music: musicNames, AgentT: agentPool('Terrorist'),
    AgentCT: agentPool('CounterTerrorist'), Keychains: keychainNames };
fs.writeFileSync(output, JSON.stringify(result));
console.log('Studio item labels (' + language + '):', Object.values(result).map(x => Object.keys(x).length).join(', '));
