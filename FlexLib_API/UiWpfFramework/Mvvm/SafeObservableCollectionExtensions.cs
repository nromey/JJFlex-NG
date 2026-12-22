// ****************************************************************************
///*!	\file SafeObservableCollectionExtensions.cs
// *	\brief In-place reconcile helpers for SafeObservableCollection
// *
// *	\copyright	Copyright 2012-2026 FlexRadio Systems.  All Rights Reserved.
// *				Unauthorized use, duplication or distribution of this software is
// *				strictly prohibited by law.
// */
// ****************************************************************************

using System;
using System.Collections.Generic;
using System.Linq;

namespace Flex.UiWpfFramework.Mvvm
{
    public static class SafeObservableCollectionExtensions
    {
        /// <summary>
        /// Reconciles <paramref name="target"/> in place to match
        /// <paramref name="source"/>: removes elements no longer in
        /// <paramref name="source"/>, inserts those that are missing, and orders
        /// the result to follow <paramref name="source"/> -- all without a
        /// Clear().  Values that remain keep their existing instance (matched by
        /// <typeparamref name="T"/>'s equality), so a bound control's SelectedItem
        /// survives the update instead of being dropped the way a Clear()+rebuild
        /// would drop it (a Reset makes a ComboBox/ListBox abandon its selection).
        /// </summary>
        /// <remarks>
        /// <typeparamref name="T"/> must implement value equality for survivors
        /// to be recognized; otherwise every element compares unequal and this
        /// degenerates into a full remove/add that defeats the purpose.
        /// Reordered elements (present before and after but at a different index)
        /// are replaced with the incoming instance rather than moved, since
        /// SafeObservableCollection has no Move; that does not preserve the
        /// instance identity of a moved element, but it keeps the final sequence
        /// correct.  Intended for the small, append/remove-style lists this app
        /// binds to (antenna lists, mode lists, etc.).
        ///
        /// Designed for collections of distinct values.  Duplicates are handled
        /// asymmetrically: target grows to repeat a value as many times as
        /// source does, but surplus copies already in target (more than source
        /// holds) are left in place rather than removed -- so for repeated values
        /// the result follows source's order but not necessarily its multiplicity.
        ///
        /// NOT internally synchronized.  The reconcile is a multi-step
        /// read-modify-write (SafeCount, then SafeGetItemAtIndex/RemoveAt/Insert
        /// per element) whose individual ops lock but whose index math spans
        /// them.  If another thread mutates the same collection between those
        /// steps the indexing can run past the end and throw, so callers must
        /// serialize access -- e.g. marshal every reconcile of a given
        /// collection onto a single (UI/dispatcher) thread.
        /// </remarks>
        public static void SyncWith<T>(this SafeObservableCollection<T> target, IEnumerable<T> source)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (source == null) throw new ArgumentNullException(nameof(source));

            List<T> incoming = source.ToList();

            // Remove elements that are no longer present.  Surviving instances
            // (including a bound control's selected item) are kept.
            for (int i = target.SafeCount - 1; i >= 0; i--)
            {
                if (!incoming.Contains(target.SafeGetItemAtIndex(i)))
                    target.RemoveAt(i);
            }

            // Walk target into the same order as incoming, reusing survivors
            // that are already in the right place.
            for (int i = 0; i < incoming.Count; i++)
            {
                if (i >= target.SafeCount)
                {
                    target.Insert(i, incoming[i]);
                    continue;
                }

                if (EqualityComparer<T>.Default.Equals(target.SafeGetItemAtIndex(i), incoming[i]))
                    continue; // already correct; keep the existing instance

                // incoming[i] may already exist further down (a reorder); drop
                // that stale copy first so the insert does not duplicate it.
                for (int j = i + 1; j < target.SafeCount; j++)
                {
                    if (EqualityComparer<T>.Default.Equals(target.SafeGetItemAtIndex(j), incoming[i]))
                    {
                        target.RemoveAt(j);
                        break;
                    }
                }

                target.Insert(i, incoming[i]);
            }
        }
    }
}
