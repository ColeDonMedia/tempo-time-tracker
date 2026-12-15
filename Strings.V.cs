namespace Tempo;

// Columns: English | es | fr | de | pt | it | ja | zh | ko      (English text is the lookup key)
public static partial class Loc
{
    static readonly string[] RowsV =
    {
        // ---- CSV export of invoices ----
        "Export line items|Exportar líneas|Exporter les lignes|Positionen exportieren|Exportar itens|Esporta righe|明細行を書き出す|导出明细行|항목 내보내기",
        "Save these invoices as a spreadsheet file for your accountant|Guarda estas facturas como hoja de cálculo para tu contable|Enregistrer ces factures en fichier tableur pour votre comptable|Diese Rechnungen als Tabellendatei für deinen Steuerberater speichern|Salve estas faturas como planilha para o seu contador|Salva queste fatture come foglio di calcolo per il tuo commercialista|これらの請求書を会計担当者向けにスプレッドシートとして保存します|将这些发票保存为电子表格文件,交给你的会计|이 청구서를 회계사용 스프레드시트 파일로 저장합니다",
        "Save every line of these invoices as a spreadsheet file|Guarda cada línea de estas facturas como hoja de cálculo|Enregistrer chaque ligne de ces factures en fichier tableur|Jede Position dieser Rechnungen als Tabellendatei speichern|Salve cada item destas faturas como planilha|Salva ogni riga di queste fatture come foglio di calcolo|これらの請求書のすべての明細行をスプレッドシートとして保存します|将这些发票的每一行保存为电子表格文件|이 청구서의 모든 항목을 스프레드시트 파일로 저장합니다",
        "There is nothing to export yet.|Todavía no hay nada que exportar.|Il n'y a encore rien à exporter.|Es gibt noch nichts zu exportieren.|Ainda não há nada para exportar.|Non c'è ancora nulla da esportare.|書き出せるものはまだありません。|目前没有可导出的内容。|아직 내보낼 항목이 없습니다.",
        "Exported {0} rows|{0} filas exportadas|{0} lignes exportées|{0} Zeilen exportiert|{0} linhas exportadas|{0} righe esportate|{0} 行を書き出しました|已导出 {0} 行|{0}행을 내보냈습니다",
        // ---- deposits ----
        "DEPOSIT REQUESTED (OPTIONAL)|DEPÓSITO SOLICITADO (OPCIONAL)|ACOMPTE DEMANDÉ (FACULTATIF)|ANZAHLUNG (OPTIONAL)|SINAL SOLICITADO (OPCIONAL)|ACCONTO RICHIESTO (FACOLTATIVO)|手付金(任意)|要求的定金(可选)|선금 요청(선택)",
        "500 or 25%|500 o 25 %|500 ou 25 %|500 oder 25 %|500 ou 25%|500 o 25%|500 または 25%|500 或 25%|500 또는 25%",
        "The deposit should be an amount like 500 or a percent like 25%.|El depósito debe ser un importe como 500 o un porcentaje como 25 %.|L'acompte doit être un montant comme 500 ou un pourcentage comme 25 %.|Die Anzahlung sollte ein Betrag wie 500 oder ein Prozentsatz wie 25 % sein.|O sinal deve ser um valor como 500 ou uma porcentagem como 25%.|L'acconto deve essere un importo come 500 o una percentuale come 25%.|手付金は 500 のような金額、または 25% のような割合で入力してください。|定金应为金额(如 500)或百分比(如 25%)。|선금은 500 같은 금액이나 25% 같은 비율이어야 합니다.",
        "Deposit due now|Depósito a pagar ahora|Acompte à payer maintenant|Jetzt fällige Anzahlung|Sinal a pagar agora|Acconto da pagare ora|今回お支払いの手付金|现应付定金|지금 내야 할 선금",
        "Balance after deposit|Saldo tras el depósito|Solde après l'acompte|Restbetrag nach Anzahlung|Saldo após o sinal|Saldo dopo l'acconto|手付金後の残高|定金后的余额|선금 이후 잔액",
    };
}
