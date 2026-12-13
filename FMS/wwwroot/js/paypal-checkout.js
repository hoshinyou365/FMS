(() => {
    const container = document.getElementById('paypal-button-container');
    if (!container) return;

    const message = document.getElementById('paypal-payment-message');
    const token = document.querySelector('#paypal-antiforgery-form input[name="__RequestVerificationToken"]')?.value;
    const jobRequestId = container.dataset.jobId;

    const showMessage = (text, isError = false) => {
        if (!message) return;
        message.hidden = false;
        message.textContent = text;
        message.classList.toggle('payment-error', isError);
    };

    const postForm = async (url, values) => {
        const body = new URLSearchParams({ ...values, __RequestVerificationToken: token || '' });
        const response = await fetch(url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/x-www-form-urlencoded;charset=UTF-8',
                'RequestVerificationToken': token || ''
            },
            body
        });
        const data = await response.json().catch(() => ({}));
        if (!response.ok) throw new Error(data.message || 'The payment request could not be completed.');
        return data;
    };

    if (!window.paypal?.Buttons) {
        showMessage('PayPal checkout could not load. Check your internet connection and Sandbox Client ID, then refresh the page.', true);
        return;
    }

    window.paypal.Buttons({
        style: { layout: 'vertical', shape: 'rect', label: 'paypal', tagline: false },
        createOrder: async () => {
            showMessage('Preparing your secure PayPal checkout…');
            const result = await postForm(container.dataset.createUrl, { jobRequestId });
            if (!result.id) throw new Error('FMS did not receive a PayPal order ID.');
            return result.id;
        },
        onApprove: async (data) => {
            showMessage('Payment approved. FMS is securely capturing the payment…');
            try {
                const result = await postForm(container.dataset.captureUrl, {
                    jobRequestId,
                    orderId: data.orderID
                });
                const payoutText = result.payoutStatus === 'Paid'
                    ? ' The freelancer payout is completed.'
                    : result.payoutStatus === 'AwaitingApproval'
                        ? ' The freelancer will receive the net amount after you approve the completed project.'
                        : result.payoutStatus === 'Processing' || result.payoutStatus === 'Pending'
                            ? ' The freelancer payout has been submitted and is processing.'
                            : ' The customer payment is recorded. The freelancer payout may need attention in Wallet.';
                showMessage(`Payment successful. FMS commission: RM ${result.commission || '0.00'}. Freelancer net: RM ${result.freelancerNet || '0.00'}.${payoutText}`);
                window.setTimeout(() => window.location.reload(), 2200);
            } catch (error) {
                showMessage(error.message || 'FMS could not confirm the payment. Please check payment history before trying again.', true);
            }
        },
        onCancel: () => showMessage('You cancelled PayPal checkout. No payment was captured.'),
        onError: (error) => {
            console.error('PayPal Checkout error', error);
            showMessage('PayPal checkout encountered an error. Check the payment history before retrying.', true);
        }
    }).render('#paypal-button-container').catch((error) => {
        console.error('PayPal button render failed', error);
        showMessage('PayPal checkout could not be displayed. Please refresh and try again.', true);
    });
})();
