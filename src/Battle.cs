// Battle actor helpers shared by the battle input and rumble hooks.
using System;
using System.Runtime.InteropServices;

namespace EterniaCoop
{
    static class Battle
    {
        // The actor array (13 slots, party first then enemies), or Zero outside battle.
        public static IntPtr Actors() { return Marshal.ReadIntPtr(Native.At(Rva.ActorArray)); }

        public static IntPtr ActorAt(IntPtr actors, int i) { return new IntPtr(actors.ToInt64() + i * Rva.ActorSize); }

        // Party slot (0-3) of a party character, from which command block it reads; -1 for anything else.
        public static int PartySlot(IntPtr actor)
        {
            int block = BlockOf(actor);
            return block < 4 ? block : -1;
        }

        // Command block (0-5) of a party character, Six Person's blocks 4-5 included; -1 for anything else.
        public static int BlockOf(IntPtr actor)
        {
            if (actor == IntPtr.Zero || Marshal.ReadInt16(actor, Actor.Kind) != 1 || Marshal.ReadByte(actor, Actor.Side) != 0) return -1;
            long block = Marshal.ReadIntPtr(actor, Actor.CmdBlock).ToInt64() - CmdBase();
            if (block < 0 || block % Rva.CmdSize != 0 || block / Rva.CmdSize >= 6) return -1;
            return (int)(block / Rva.CmdSize);
        }

        // Six command blocks exist (Six Person Battle Expansion moved them into its own memory); else the game's four.
        public static bool SixBlocks() { return Actors() != IntPtr.Zero && CmdBase() != Native.Base + Rva.CmdBlocks; }

        // The party is in place, so SixBlocks' answer can be trusted (false while a battle is still being set up).
        public static bool BlocksKnown()
        {
            IntPtr actors = Actors();
            if (actors == IntPtr.Zero) return false;
            for (int i = 0; i < Rva.ActorCount; i++) if (BaseFrom(ActorAt(actors, i)) != 0) return true;
            return false;
        }

        // Command blocks 0-5 with a party member (standing or down) in this battle are set in `blocks`, the others left alone.
        public static void MarkMembers(bool[] blocks)
        {
            IntPtr actors = Actors();
            if (actors == IntPtr.Zero) return;
            for (int i = 0; i < Rva.ActorCount; i++)
            {
                IntPtr a = ActorAt(actors, i);
                if (BaseFrom(a) != 0) blocks[Marshal.ReadByte(a, Actor.Block)] = true;
            }
        }

        public static IntPtr CmdBlock(int slot) { return new IntPtr(CmdBase() + slot * Rva.CmdSize); }

        // Where the command blocks are this battle: Rva.CmdBlocks in the game, but a mod may move them (Six Person
        // Battle Expansion keeps six blocks, 0x20 apart, in its own memory and redirects the game's accesses). The party
        // actors' block pointers (+0xF0, block index at +0x56) say where they really are. The actor it was read from is
        // checked again every time: the actor list stays at one address from battle to battle, the blocks may not.
        static long cmdBase;
        static IntPtr cmdBaseActor;

        // The blocks' start according to a party actor (standing or down), 0 when it isn't one.
        static long BaseFrom(IntPtr a)
        {
            if (a == IntPtr.Zero) return 0;
            short kind = Marshal.ReadInt16(a, Actor.Kind);
            long ptr = Marshal.ReadIntPtr(a, Actor.CmdBlock).ToInt64();
            if ((kind != 1 && kind != 2) || Marshal.ReadByte(a, Actor.Side) != 0 || ptr == 0) return 0;
            int block = Marshal.ReadByte(a, Actor.Block);
            return block < 6 ? ptr - block * Rva.CmdSize : 0;
        }

        public static long CmdBase()
        {
            IntPtr actors = Actors();
            long fallback = Native.Base + Rva.CmdBlocks;
            if (actors == IntPtr.Zero) return fallback;
            IntPtr known = cmdBaseActor;
            long at = known.ToInt64() - actors.ToInt64();
            if (at >= 0 && at < Rva.ActorCount * Rva.ActorSize)
            {
                long b = BaseFrom(known);
                if (b != 0 && b == cmdBase) return b;
            }
            for (int i = 0; i < Rva.ActorCount; i++)
            {
                IntPtr a = ActorAt(actors, i);
                long b = BaseFrom(a);
                if (b == 0) continue;
                if (b != fallback && b != cmdBase)
                    Plugin.Log.LogMessage("Battle command blocks moved by another mod: using " + b.ToString("X") + ".");
                cmdBase = b;
                cmdBaseActor = a;
                return b;
            }
            return fallback;
        }

        // In a battle with its menu open (the battle is paused). Holding the target button pauses the battle the same
        // way, but that isn't the menu. Rva.BattleFlags is checked by Features.CoopBattle.
        public static bool MenuOpen()
        {
            return Features.CoopBattle && Native.Base != 0 && Actors() != IntPtr.Zero &&
                (Marshal.ReadByte(Native.At(Rva.BattleFlags)) & 1) != 0 && TargetingBlock() < 0;
        }

        // The command block (0-5) of the party member choosing a target right now (holding the target button,
        // outside the battle menu), or -1.
        public static int TargetingBlock()
        {
            IntPtr actors = Actors();
            int t = Marshal.ReadByte(Native.At(Rva.TargetActor));
            if (actors == IntPtr.Zero || t == 0 || t > Rva.ActorCount || Marshal.ReadByte(Native.At(Rva.MenuOpener)) != 0) return -1;
            int block = Marshal.ReadByte(ActorAt(actors, t - 1), Actor.Block);
            return block < 6 ? block : -1;   // Six Person's 5th/6th members can be played with character choice
        }
    }
}
