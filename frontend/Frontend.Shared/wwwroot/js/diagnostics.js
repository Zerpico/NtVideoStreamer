window.restoreExpandedRows = function(tableSelector, expandedKeys) {
    const table = document.querySelector(tableSelector);
    if (!table) return;
    
    const rows = table.querySelectorAll('tr.ant-table-row');
    rows.forEach(row => {
        const key = row.getAttribute('data-row-key');
        if (key && expandedKeys.includes(key)) {
            row.classList.add('ant-table-row-expanded');
            
            const nextRow = row.nextElementSibling;
            if (nextRow && nextRow.classList.contains('ant-table-expanded-row')) {
                nextRow.style.display = '';
                nextRow.classList.remove('ant-table-expanded-row-hide');
            }
        }
    });
};
