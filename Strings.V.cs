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
        // ---- automatic late fees ----
        "Apply late fees automatically|Aplicar recargos por mora automáticamente|Appliquer automatiquement les pénalités de retard|Verzugsgebühren automatisch berechnen|Aplicar multas por atraso automaticamente|Applica automaticamente le penali di mora|延滞料を自動で適用する|自动收取滞纳金|연체료 자동 적용",
        "Adds the late fee above once to each unpaid invoice after its grace period. Undo is offered each time.|Añade el recargo anterior una vez a cada factura impagada tras su periodo de gracia. Siempre se ofrece Deshacer.|Ajoute la pénalité ci-dessus une fois à chaque facture impayée après son délai de grâce. Annuler est proposé à chaque fois.|Fügt die obige Verzugsgebühr einmal zu jeder unbezahlten Rechnung nach der Karenzzeit hinzu. Rückgängig wird jedes Mal angeboten.|Adiciona a multa acima uma vez a cada fatura não paga após o período de carência. Desfazer é oferecido a cada vez.|Aggiunge la penale di mora indicata sopra una volta a ogni fattura non pagata dopo il periodo di tolleranza. Annulla è proposto ogni volta.|上記の延滞料を、猶予期間後の未払い請求書に1回だけ追加します。毎回「元に戻す」を表示します。|在宽限期后,对每张未付发票仅收取一次上述滞纳金。每次都可撤销。|유예 기간이 지난 미결제 청구서마다 위 연체료를 한 번만 추가합니다. 매번 실행 취소를 제공합니다.",
        "Late fees added to {0} invoices|Recargos por mora añadidos a {0} facturas|Pénalités de retard ajoutées à {0} factures|Verzugsgebühren zu {0} Rechnungen hinzugefügt|Multas por atraso adicionadas a {0} faturas|Penali di mora aggiunte a {0} fatture|{0} 件の請求書に延滞料を追加しました|已向 {0} 张发票添加滞纳金|청구서 {0}건에 연체료를 추가했습니다",
        "Late fee removed|Recargo eliminado|Pénalité supprimée|Verzugsgebühr entfernt|Multa removida|Penale rimossa|延滞料を削除しました|已移除滞纳金|연체료를 삭제했습니다",
        // ---- e-invoice (UBL XML) ----
        "Export e-invoice (UBL XML)|Exportar factura electrónica (UBL XML)|Exporter la facture électronique (UBL XML)|E-Rechnung exportieren (UBL-XML)|Exportar fatura eletrônica (UBL XML)|Esporta fattura elettronica (UBL XML)|電子インボイスを書き出す(UBL XML)|导出电子发票(UBL XML)|전자 청구서 내보내기(UBL XML)",
        "E-invoice XML saved|XML de la factura electrónica guardado|XML de la facture électronique enregistré|E-Rechnungs-XML gespeichert|XML da fatura eletrônica salvo|XML della fattura elettronica salvato|電子インボイスの XML を保存しました|电子发票 XML 已保存|전자 청구서 XML을 저장했습니다",
        "A quote can't be sent as an e-invoice. Convert it to an invoice first.|Un presupuesto no se puede enviar como factura electrónica. Conviértelo primero en factura.|Un devis ne peut pas être envoyé comme facture électronique. Convertissez-le d'abord en facture.|Ein Angebot kann nicht als E-Rechnung gesendet werden. Wandeln Sie es zuerst in eine Rechnung um.|Um orçamento não pode ser enviado como fatura eletrônica. Converta-o primeiro em fatura.|Un preventivo non può essere inviato come fattura elettronica. Convertilo prima in fattura.|見積書は電子インボイスとして送れません。先に請求書に変換してください。|报价单不能作为电子发票发送。请先转换为发票。|견적서는 전자 청구서로 보낼 수 없습니다. 먼저 청구서로 변환하세요.",
    };
}
