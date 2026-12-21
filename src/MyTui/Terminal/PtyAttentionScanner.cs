namespace MyTui.Terminal;

[Flags]
public enum PtySignal : byte
{
    None         = 0,
    Bell         = 1 << 0, // Standalone BEL (0x07), never an OSC terminator
    Osc9Notify   = 1 << 1, // ESC ] 9 ; <body> (excluding ConEmu 9;4 and 9;9)
    Osc777Notify = 1 << 2, // ESC ] 777 ; notify ; <title> ; <body>
}

/// <summary>
/// Allocation-free, chunk-boundary-safe scanner for BEL, OSC 9, and OSC 777
/// notifications in a child PTY UTF-8 byte stream.
/// </summary>
public sealed class PtyAttentionScanner
{
    private const byte Bel = 0x07;
    private const byte Can = 0x18;
    private const byte Sub = 0x1A;
    private const byte Esc = 0x1B;

    private static ReadOnlySpan<byte> Osc777Prefix => "777;notify;"u8;

    private State _state;
    private PtySignal _pending;
    private byte _matchIndex;

    public PtySignal Scan(ReadOnlySpan<byte> data)
    {
        PtySignal detected = PtySignal.None;
        int i = 0;

        while (i < data.Length)
        {
            // Fast-skip plain output using SIMD when not inside an escape sequence.
            if (_state == State.Ground)
            {
                int next = data[i..].IndexOfAny(Bel, Esc);
                if (next < 0)
                {
                    break;
                }

                i += next;
            }

            detected |= Step(data[i++]);
        }

        return detected;
    }

    public void Reset()
    {
        _state = State.Ground;
        _pending = PtySignal.None;
        _matchIndex = 0;
    }

    private PtySignal Step(byte b)
    {
        switch (_state)
        {
            case State.Ground:
                if (b == Bel)
                {
                    return PtySignal.Bell;
                }

                if (b == Esc)
                {
                    _state = State.Escape;
                }

                return PtySignal.None;

            case State.Escape:
                if (b == (byte)']')
                {
                    _state = State.OscCode;
                    return PtySignal.None;
                }

                if (b == Esc)
                {
                    return PtySignal.None; // Stay in Escape
                }

                _state = State.Ground;
                return b == Bel ? PtySignal.Bell : PtySignal.None;

            case State.OscEscape:
                if (b == (byte)'\\') // ST (ESC \)
                {
                    PtySignal signal = _pending;
                    Reset();
                    return signal;
                }

                if (b == (byte)']') // New OSC aborted the previous one
                {
                    Reset();
                    _state = State.OscCode;
                    return PtySignal.None;
                }

                Reset();
                if (b == Esc)
                {
                    _state = State.Escape;
                }

                return PtySignal.None;
        }

        // Common terminators / aborts for all in-progress OSC states
        if (b == Bel)
        {
            PtySignal signal = _pending;
            Reset();
            return signal;
        }

        if (b == Esc)
        {
            _state = State.OscEscape;
            return PtySignal.None;
        }

        if (b is Can or Sub)
        {
            Reset();
            return PtySignal.None;
        }

        switch (_state)
        {
            case State.OscCode:
                if (b == (byte)'7')
                {
                    _state = State.Osc777;
                    _matchIndex = 1;
                }
                else if (b == (byte)'9')
                {
                    _state = State.Osc9;
                }
                else
                {
                    _state = State.OscDrain;
                }

                break;

            case State.Osc777:
                if (b == Osc777Prefix[_matchIndex])
                {
                    if (++_matchIndex == Osc777Prefix.Length)
                    {
                        _pending = PtySignal.Osc777Notify;
                        _state = State.OscDrain;
                    }
                }
                else
                {
                    _state = State.OscDrain;
                }

                break;

            case State.Osc9:
                // Only "9;" is valid here (ignores OSC 99 Kitty notifications, etc.)
                _state = b == (byte)';' ? State.Osc9BodyStart : State.OscDrain;
                break;

            case State.Osc9BodyStart:
                // Defer verdict on leading '4' or '9' until we see if ';' follows.
                if (b is (byte)'4' or (byte)'9')
                {
                    _state = State.Osc9ConEmuCandidate;
                }
                else
                {
                    _pending = PtySignal.Osc9Notify;
                    _state = State.OscDrain;
                }

                break;

            case State.Osc9ConEmuCandidate:
                // "9;4;..." (progress) and "9;9;..." (CWD) are ConEmu extensions.
                // "9;4 tests failed" or "9;90% done" still count as notifications.
                if (b != (byte)';')
                {
                    _pending = PtySignal.Osc9Notify;
                }

                _state = State.OscDrain;
                break;

            case State.OscDrain:
                break;
        }

        return PtySignal.None;
    }

    private enum State : byte
    {
        Ground,
        Escape,
        OscCode,
        Osc777,
        Osc9,
        Osc9BodyStart,
        Osc9ConEmuCandidate,
        OscDrain,
        OscEscape,
    }
}
