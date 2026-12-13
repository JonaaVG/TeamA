import { ref, computed } from 'vue'

// Roving tabindex: only one row is in the tab order, arrow keys move between rows
export function useRowNavigation(items, idKey) {
    const activeId = ref(null)

    // Fall back to the first row when the active row no longer exists
    const tabbableId = computed(() =>
        items.value.some((item) => item[idKey] === activeId.value)
            ? activeId.value
            : items.value[0]?.[idKey]
    )

    const onRowKeydown = (event) => {
        const rows = [...event.currentTarget.parentElement.rows]
        const index = rows.indexOf(event.currentTarget)
        const target = { ArrowDown: index + 1, ArrowUp: index - 1, Home: 0, End: rows.length - 1 }[event.key]
        if (target === undefined) return
        event.preventDefault()
        rows[target]?.focus()
    }

    return { activeId, tabbableId, onRowKeydown }
}