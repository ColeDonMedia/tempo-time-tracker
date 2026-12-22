namespace Tempo;

// Columns: English | es | fr | de | pt | it | ja | zh | ko      (English text is the lookup key)
public static partial class Loc
{
    static readonly string[] RowsW =
    {
        "No expenses match these filters. Choose another project or status to export.|Ningún gasto coincide con estos filtros. Elija otro proyecto o estado para exportar.|Aucune dépense ne correspond à ces filtres. Choisissez un autre projet ou statut pour exporter.|Keine Ausgaben passen zu diesen Filtern. Wählen Sie zum Exportieren ein anderes Projekt oder einen anderen Status.|Nenhuma despesa corresponde a estes filtros. Escolha outro projeto ou status para exportar.|Nessuna spesa corrisponde a questi filtri. Scelga un altro progetto o stato per esportare.|この条件に一致する経費はありません。書き出すには別のプロジェクトか状態を選んでください。|没有符合这些筛选条件的支出。请选择其他项目或状态后再导出。|이 필터에 맞는 경비가 없습니다. 내보내려면 다른 프로젝트나 상태를 선택하세요.",
        // ---- client statements, receipts, duplicate, payment export ----
        "Client statement (PDF)|Extracto de cliente (PDF)|Relevé client (PDF)|Kontoauszug für Kunden (PDF)|Extrato do cliente (PDF)|Estratto conto cliente (PDF)|顧客残高明細書 (PDF)|客户对账单 (PDF)|고객 거래 명세서 (PDF)",
        "Lists the invoices and payments in these dates, what is still owed, and how overdue it is.|Muestra las facturas y los pagos de estas fechas, lo que aún se debe y su antigüedad.|Liste les factures et les paiements de la période, le solde dû et son ancienneté.|Listet die Rechnungen und Zahlungen im Zeitraum auf, was noch offen ist und wie lange es überfällig ist.|Lista as faturas e os pagamentos nestas datas, o que ainda está em aberto e há quanto tempo está vencido.|Elenca fatture e pagamenti del periodo, quanto è ancora dovuto e da quanto è scaduto.|この期間の請求書と入金、未払い額、延滞期間を一覧にします。|列出此期间的发票和付款、未结金额以及逾期时长。|이 기간의 청구서와 입금, 미수금, 연체 기간을 정리합니다.",
        "Save PDF…|Guardar PDF…|Enregistrer le PDF…|PDF speichern…|Salvar PDF…|Salva PDF…|PDF を保存…|保存 PDF…|PDF 저장…",
        "Statement saved|Extracto guardado|Relevé enregistré|Kontoauszug gespeichert|Extrato salvo|Estratto conto salvato|明細書を保存しました|对账单已保存|명세서를 저장했습니다",
        "There are no invoices or payments for this client in these dates.|No hay facturas ni pagos de este cliente en estas fechas.|Aucune facture ni aucun paiement pour ce client sur cette période.|Für diesen Kunden gibt es in diesem Zeitraum keine Rechnungen oder Zahlungen.|Não há faturas nem pagamentos deste cliente nestas datas.|Non ci sono fatture né pagamenti per questo cliente nel periodo.|この期間には、この顧客の請求書も入金もありません。|此期间内该客户没有发票或付款。|이 기간에는 이 고객의 청구서나 입금이 없습니다.",
        "Export payments|Exportar pagos|Exporter les paiements|Zahlungen exportieren|Exportar pagamentos|Esporta pagamenti|入金を書き出す|导出付款|입금 내보내기",
        "Save the money received on these invoices as a spreadsheet file|Guarde el dinero cobrado de estas facturas como hoja de cálculo|Enregistrer les sommes reçues sur ces factures dans un tableur|Die Zahlungseingänge zu diesen Rechnungen als Tabelle speichern|Salve o dinheiro recebido nestas faturas como planilha|Salva gli incassi di queste fatture in un foglio di calcolo|これらの請求書の入金額を表計算ファイルとして保存します|将这些发票的到账款项保存为电子表格|이 청구서의 입금 내역을 스프레드시트 파일로 저장합니다",
        "Payment receipt (PDF)|Recibo de pago (PDF)|Reçu de paiement (PDF)|Zahlungsbeleg (PDF)|Recibo de pagamento (PDF)|Ricevuta di pagamento (PDF)|領収書 (PDF)|付款收据 (PDF)|입금 영수증 (PDF)",
        "PAYMENT|PAGO|PAIEMENT|ZAHLUNG|PAGAMENTO|PAGAMENTO|入金|付款|입금",
        "Payment|Pago|Paiement|Zahlung|Pagamento|Pagamento|入金|付款|입금",
        "Receipt saved|Recibo guardado|Reçu enregistré|Zahlungsbeleg gespeichert|Recibo salvo|Ricevuta salvata|領収書を保存しました|收据已保存|영수증을 저장했습니다",
        "Duplicate invoice|Duplicar factura|Dupliquer la facture|Rechnung duplizieren|Duplicar fatura|Duplica fattura|請求書を複製|复制发票|청구서 복제",
        "Duplicate quote|Duplicar presupuesto|Dupliquer le devis|Angebot duplizieren|Duplicar orçamento|Duplica preventivo|見積書を複製|复制报价单|견적서 복제",
        "This project's fixed fee is now billed more than once. Check the copy before you send it.|La tarifa fija de este proyecto queda facturada más de una vez. Revise la copia antes de enviarla.|Le forfait de ce projet est désormais facturé plus d'une fois. Vérifiez la copie avant de l'envoyer.|Das Festhonorar dieses Projekts ist jetzt mehr als einmal berechnet. Prüfen Sie die Kopie vor dem Versenden.|O valor fixo deste projeto agora está faturado mais de uma vez. Confira a cópia antes de enviar.|Il compenso fisso di questo progetto risulta ora fatturato più di una volta. Controlli la copia prima di inviarla.|このプロジェクトの固定料金が二重に請求されています。送る前に複製を確認してください。|此项目的固定费用现已被重复开票。发送前请检查副本。|이 프로젝트의 고정 요금이 두 번 이상 청구되었습니다. 보내기 전에 사본을 확인하세요.",
        "{0} created as a copy of {1}|{0} creado como copia de {1}|{0} créé à partir de {1}|{0} als Kopie von {1} erstellt|{0} criado como cópia de {1}|{0} creato come copia di {1}|{1} を複製して {0} を作成しました|已复制 {1} 生成 {0}|{1}의 사본 {0} 생성됨",
        "STATEMENT|ESTADO DE CUENTA|RELEVÉ DE COMPTE|KONTOAUSZUG|EXTRATO|ESTRATTO CONTO|残高明細書|对账单|거래 명세서",
        "RECEIPT|RECIBO|REÇU|ZAHLUNGSBELEG|RECIBO|RICEVUTA|領収書|收据|영수증",
        "INVOICED|FACTURADO|FACTURÉ|BERECHNET|FATURADO|FATTURATO|請求額|开票金额|청구액",
        "RECEIVED|COBRADO|REÇU|ERHALTEN|RECEBIDO|INCASSATO|入金額|已收金额|입금액",
        "BALANCE|SALDO|SOLDE|SALDO|SALDO|SALDO|残高|余额|잔액",
        "Opening balance|Saldo inicial|Solde d'ouverture|Anfangssaldo|Saldo inicial|Saldo iniziale|繰越残高|期初余额|기초 잔액",
        "Not yet due|No vencido|Non échu|Noch nicht fällig|A vencer|Non ancora scaduto|期限前|未到期|기한 전",
        "1–30 days|1–30 días|1 à 30 jours|1–30 Tage|1–30 dias|1–30 giorni|1～30日|1–30 天|1–30일",
        "31–60 days|31–60 días|31 à 60 jours|31–60 Tage|31–60 dias|31–60 giorni|31～60日|31–60 天|31–60일",
        "61–90 days|61–90 días|61 à 90 jours|61–90 Tage|61–90 dias|61–90 giorni|61～90日|61–90 天|61–90일",
        "Over 90 days|Más de 90 días|Plus de 90 jours|Über 90 Tage|Mais de 90 dias|Oltre 90 giorni|90日超|超过 90 天|90일 초과",
        "Payment date|Fecha de pago|Date de paiement|Zahlungsdatum|Data do pagamento|Data del pagamento|入金日|付款日期|입금일",
        "Payment method|Forma de pago|Mode de paiement|Zahlungsart|Forma de pagamento|Metodo di pagamento|支払方法|付款方式|결제 수단",
        "Reference|Referencia|Référence|Referenz|Referência|Riferimento|参照番号|参考号|참조 번호",
        "Invoice total|Total de la factura|Total de la facture|Rechnungsbetrag|Total da fatura|Totale fattura|請求合計|发票总额|청구 총액",
        "Amount received|Importe recibido|Montant reçu|Erhaltener Betrag|Valor recebido|Importo ricevuto|受領額|收款金额|받은 금액",
        "Balance after this payment|Saldo tras este pago|Solde après ce paiement|Restbetrag nach dieser Zahlung|Saldo após este pagamento|Saldo dopo questo pagamento|この入金後の残高|本次付款后的余额|이번 입금 후 잔액",
        "Thank you for your payment.|Gracias por su pago.|Merci pour votre paiement.|Vielen Dank für Ihre Zahlung.|Obrigado pelo seu pagamento.|Grazie per il pagamento.|お支払いありがとうございます。|感谢您的付款。|입금해 주셔서 감사합니다.",
    };
}
