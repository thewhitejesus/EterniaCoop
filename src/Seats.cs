// Which party member each player really plays with character choice: the saved choice, bent only as far as today's
// party, controllers and input players make necessary. Plain arithmetic without the game or Unity, so that
// research/tests/SeatsTest.cs can try every combination.
namespace EterniaCoop
{
    static class SeatRules
    {
        public const int Count = 6;

        // saved: seat (0-5) each player picked, all different. exists: the seat has a party member now. here: the player has
        // a controller. people: players who can play (4, or 6 with Six Person). inputs: the game's input players.
        // Returns each player's seat, all different. A player who gets a seat that doesn't exist can't play right now.
        //   - Nobody whose own choice works is moved for somebody who isn't connected.
        //   - Connected players whose member doesn't exist get one nobody connected plays (one nobody picked, if possible).
        //   - Input player 1 only drives the leader. When everyone else's inputs run out because nobody connected plays the
        //     leader, the last player moves there.
        public static int[] Effective(int[] saved, bool[] exists, bool[] here, int people, int inputs)
        {
            var seat = new[] { -1, -1, -1, -1, -1, -1 };
            var taken = new bool[Count];
            var picked = new bool[Count];
            for (int p = 0; p < people; p++) picked[saved[p]] = true;

            for (int p = 0; p < people; p++) if (here[p] && exists[saved[p]]) Take(seat, taken, p, saved[p]);
            for (int p = 0; p < people; p++)
            {
                if (!here[p] || seat[p] >= 0) continue;
                int s = Free(taken, exists, picked);
                if (s < 0) s = Free(taken, exists, null);
                if (s >= 0) Take(seat, taken, p, s);
            }
            int playing = 0, last = -1;
            for (int p = 0; p < people; p++) if (seat[p] >= 0) { playing++; last = p; }
            if (exists[0] && !taken[0] && playing > 0 && playing > inputs - 1) { taken[seat[last]] = false; Take(seat, taken, last, 0); }

            for (int p = 0; p < people; p++) if (seat[p] < 0 && !here[p] && exists[saved[p]] && !taken[saved[p]]) Take(seat, taken, p, saved[p]);
            for (int p = 0; p < people; p++)
            {
                if (seat[p] >= 0 || here[p]) continue;
                int s = Free(taken, exists, null);
                if (s >= 0) Take(seat, taken, p, s);
            }
            // The rest only keep the list complete: seats without a member, or players who can't play now.
            for (int p = 0; p < Count; p++) if (seat[p] < 0 && !taken[saved[p]]) Take(seat, taken, p, saved[p]);
            for (int p = 0; p < Count; p++) if (seat[p] < 0) Take(seat, taken, p, Free(taken, null, null));
            return seat;
        }

        // `person` takes `seat`; whoever had it gets that person's old one. Nobody else moves.
        public static int[] Swap(int[] seats, int seat, int person)
        {
            var result = (int[])seats.Clone();
            for (int p = 0; p < Count; p++) if (result[p] == seat) result[p] = seats[person];
            result[person] = seat;
            return result;
        }

        // The saved choice after an edit in the manager: `person` takes `seat` and whoever plays it now gets that person's
        // seat, as shown. Of all choices with exactly that result, the one closest to what was saved, so that a pick that
        // can't be played right now (a smaller party...) isn't lost to somebody else's edit. Null: not possible right now
        // (with fewer input players than people, somebody has to play the leader).
        public static int[] Edit(int[] saved, bool[] exists, bool[] here, int people, int inputs, int seat, int person)
        {
            var want = Swap(Effective(saved, exists, here, people, inputs), seat, person);
            int[] best = null;
            int fewest = Count + 1;
            foreach (var choice in Orders())
            {
                int changed = 0;
                for (int p = 0; p < Count; p++) if (choice[p] != saved[p]) changed++;
                if (changed >= fewest) continue;
                var got = Effective(choice, exists, here, people, inputs);
                bool same = got[person] == seat;
                for (int p = 0; same && p < people; p++) same = !here[p] || !exists[want[p]] || got[p] == want[p];
                if (same) { best = choice; fewest = changed; }
            }
            return best == null ? null : (int[])best.Clone();
        }

        static System.Collections.Generic.List<int[]> orders;   // all 720 ways to hand out the seats

        static System.Collections.Generic.List<int[]> Orders()
        {
            if (orders != null) return orders;
            var all = new System.Collections.Generic.List<int[]>();
            AddOrders(all, new int[Count], new bool[Count], 0);
            return orders = all;
        }
        static void AddOrders(System.Collections.Generic.List<int[]> all, int[] order, bool[] used, int n)
        {
            if (n == Count) { all.Add((int[])order.Clone()); return; }
            for (int s = 0; s < Count; s++)
                if (!used[s]) { used[s] = true; order[n] = s; AddOrders(all, order, used, n + 1); used[s] = false; }
        }

        static void Take(int[] seat, bool[] taken, int p, int s) { seat[p] = s; taken[s] = true; }

        static int Free(bool[] taken, bool[] exists, bool[] avoid)
        {
            for (int s = 0; s < Count; s++) if (!taken[s] && (exists == null || exists[s]) && (avoid == null || !avoid[s])) return s;
            return -1;
        }
    }
}
