// Universal JIT Script for StikDebug / LiveContainer (iOS 26 / iOS 27 TXM)
const CMD_DETACH = 0;
const CMD_PREPARE_REGION = 1;
const CMD_NEW_BREAKPOINTS = 2;
const commands = {
    [CMD_DETACH]: JIT26Detach,
    [CMD_PREPARE_REGION]: JIT26PrepareRegion,
    [CMD_NEW_BREAKPOINTS]: JIT26NewBreakpoints
};
const legacyCommands = {
    [0x68]: JIT26NewBreakpoints,
    [0x69]: JIT26HandleBrk0x69,
    [0xf00d]: JIT26HandleBrk0xf00d
};

const LOG_INFO = 1;
const LOG_VERBOSE = 2;
let logLevel = LOG_INFO;
function log_verbose(msg) {
    if (logLevel >= LOG_VERBOSE) log(msg);
}

let tid, x0, x1, x16, pc;
let detached = false;
let continuesWithSignal = true;
let pid = get_pid();
let attachResponse = send_command(`vAttach;${pid.toString(16)}`);
log(`pid = ${pid}`);
log(`attach_response = ${attachResponse}`);

let totalBreakpoints = 0;
let consecutiveParseFailures = 0;
let nextCmd = `c`;
while (!detached) {
    totalBreakpoints++;
    let brkResponse = send_command(nextCmd);
    nextCmd = `c`;
    log_verbose(`brkResponse = ${brkResponse}`);

    if (!brkResponse || /^[WXE]/.test(brkResponse)) {
        log(`Stopping script loop on target response: ${brkResponse || 'empty'}`);
        break;
    }

    let sigMatch = /^T(?<sig>[0-9a-fA-F]{2})/.exec(brkResponse);
    let signum = sigMatch ? sigMatch.groups['sig'] : null;

    let tmpMatch = /(?:^T[0-9a-fA-F]+|;)thread:(?<tid>[0-9a-fA-F]+);/.exec(brkResponse);
    tid = tmpMatch ? tmpMatch.groups['tid'] : null;
    tmpMatch = /(?:^|;)20:(?<reg>[0-9a-fA-F]{16});/.exec(brkResponse);
    pc = tmpMatch ? tmpMatch.groups['reg'] : null;
    tmpMatch = /(?:^|;)10:(?<reg>[0-9a-fA-F]{16});/.exec(brkResponse);
    x16 = tmpMatch ? tmpMatch.groups['reg'] : null;

    if (tid && !pc) {
        let rPc = send_command(`p20;thread:${tid};`);
        if (rPc && /^[0-9a-fA-F]{16}$/.test(rPc)) pc = rPc;
    }
    if (tid && !x16) {
        let rX16 = send_command(`p10;thread:${tid};`);
        if (rX16 && /^[0-9a-fA-F]{16}$/.test(rX16)) x16 = rX16;
    }

    if (!tid || !pc || !x16) {
        consecutiveParseFailures++;
        log(`Failed to extract registers (#${consecutiveParseFailures}): tid=${tid}, pc=${pc}, x16=${x16}`);
        if (consecutiveParseFailures >= 8) break;
        if (continuesWithSignal && signum && tid) {
            nextCmd = `vCont;S${signum}:${tid}`;
        }
        continue;
    }
    consecutiveParseFailures = 0;
    pc = littleEndianHexStringToNumber(pc);
    x16 = littleEndianHexStringToNumber(x16);

    let instructionResponse = send_command(`m${pc.toString(16)},4`);
    if (!instructionResponse || !/^[0-9a-fA-F]{8}$/.test(instructionResponse)) {
        if (continuesWithSignal && signum) {
            nextCmd = `vCont;S${signum}:${tid}`;
        }
        continue;
    }
    let instrU32 = littleEndianHexToU32(instructionResponse);

    if ((instrU32 & 0xFFE0001F) >>> 0 != 0xD4200000) {
        if (continuesWithSignal && signum) {
            nextCmd = `vCont;S${signum}:${tid}`;
        }
        continue;
    }

    let brkImmediate = extractBrkImmediate(instrU32);
    if (legacyCommands[brkImmediate] != undefined) {
        tmpMatch = /(?:^|;)00:(?<reg>[0-9a-fA-F]{16});/.exec(brkResponse);
        x0 = tmpMatch ? tmpMatch.groups['reg'] : null;
        tmpMatch = /(?:^|;)01:(?<reg>[0-9a-fA-F]{16});/.exec(brkResponse);
        x1 = tmpMatch ? tmpMatch.groups['reg'] : null;
        if (!x0) {
            let rX0 = send_command(`p0;thread:${tid};`);
            if (rX0 && /^[0-9a-fA-F]{16}$/.test(rX0)) x0 = rX0;
        }
        if (!x1) {
            let rX1 = send_command(`p1;thread:${tid};`);
            if (rX1 && /^[0-9a-fA-F]{16}$/.test(rX1)) x1 = rX1;
        }
        if (!x0 || !x1) continue;
        x0 = littleEndianHexStringToNumber(x0);
        x1 = littleEndianHexStringToNumber(x1);

        let pcPlus4 = numberToLittleEndianHexString(pc + 4n);
        send_command(`P20=${pcPlus4};thread:${tid};`);
        legacyCommands[brkImmediate](brkResponse);
    } else if (continuesWithSignal && signum) {
        // Forward non-JIT brk instructions (e.g. __builtin_trap) instead of re-executing forever
        nextCmd = `vCont;S${signum}:${tid}`;
    }
}

function JIT26Detach() {
    send_command(`D`);
    detached = true;
}

function JIT26NewBreakpoints(brkResponse) {
    let memResponse = send_command(`m${x0.toString(16)},${x1}`);
    let scriptText = hexToAscii(memResponse);
    try { eval(scriptText); } catch (err) { log(`Script failed: ${err}`); }
}

function JIT26HandleBrk0x69(brkResponse) {
    send_command(`P0=E0000069;thread:${tid};`);
}

function JIT26HandleBrk0xf00d(brkResponse) {
    const command = commands[x16];
    if (command !== undefined) command(brkResponse);
}

function JIT26PrepareRegion(brkResponse) {
    if (x0 == 0n && x1 == 0n) return;
    let jitPageAddress = x0;
    if (x0 == 0n) {
        let requestRXResponse = send_command(`_M${x1.toString(16)},rx`);
        if (!requestRXResponse || requestRXResponse.length < 6 || requestRXResponse.startsWith('E') || !/^[0-9a-fA-F]+$/.test(requestRXResponse)) {
            log(`_M allocation failed (${requestRXResponse || 'empty'}) for ${x1} B`);
            send_command(`P0=0000000000000000;thread:${tid};`);
            return;
        }
        jitPageAddress = BigInt(`0x${requestRXResponse}`);
        log(`Allocated TXM RX pool: 0x${jitPageAddress.toString(16)} (${x1} B)`);
    }
    prepare_memory_region(jitPageAddress, x1);
    send_command(`P0=${numberToLittleEndianHexString(jitPageAddress)};thread:${tid};`);
}

function littleEndianHexStringToNumber(hexStr) {
    const bytes = [];
    for (let i = 0; i < hexStr.length; i += 2) bytes.push(parseInt(hexStr.substr(i, 2), 16));
    let num = 0n;
    for (let i = 4; i >= 0; i--) num = (num << 8n) | BigInt(bytes[i]);
    return num;
}

function numberToLittleEndianHexString(num) {
    const bytes = [];
    for (let i = 0; i < 5; i++) { bytes.push(Number(num & 0xFFn)); num >>= 8n; }
    while (bytes.length < 8) bytes.push(0);
    return bytes.map(b => b.toString(16).padStart(2, '0')).join('');
}

function littleEndianHexToU32(hexStr) {
    return parseInt(hexStr.match(/../g).reverse().join(''), 16);
}

function extractBrkImmediate(u32) {
    return (u32 >> 5) & 0xFFFF;
}

function hexToAscii(hexStr) {
    let str = '';
    for (let i = 0; i < hexStr.length; i += 2) {
        const b = parseInt(hexStr.substr(i, 2), 16);
        if (b === 0) break;
        str += String.fromCharCode(b);
    }
    return str;
}
